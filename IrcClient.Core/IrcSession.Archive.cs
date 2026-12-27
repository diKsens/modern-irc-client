using System.Globalization;
using System.Text;

namespace IrcClient.Core;

/// <param name="Id">Nummer im Archiv, damit holt <see cref="IrcSession.ArchiveContextAsync"/> die Zeilen davor und danach.</param>
/// <param name="Time">Ortszeit nach der Uhr dieses Rechners.</param>
/// <param name="Window">Channel oder Gesprächspartner.</param>
/// <param name="Text">Wie eine Zeile im Log: "&lt;nick&gt; text".</param>
/// <param name="BouncerTime">Millisekunden seit 1970 nach der Uhr des Bouncers.</param>
public sealed record ArchiveHit(long Id, DateTime Time, string Window, string Text, LineKind Kind, string Nick, string Message, long BouncerTime);

internal sealed record ArchiveAnswer(List<ArchiveHit> Hits, bool More);

/// <summary>
/// Langzeitarchiv des ZNC-Moduls "modernirc". Fragen und Antworten sind private Nachrichten an das Modul,
/// der Bouncer reicht sie nicht ans Netz weiter.
/// </summary>
public sealed partial class IrcSession
{
    private const int MaxSearchWords = 10;
    private const int OlderPage = 100;

    private sealed class ArchiveRequest
    {
        public readonly List<ArchiveHit> Hits = [];
        public readonly TaskCompletionSource<ArchiveAnswer?> Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private readonly Dictionary<int, ArchiveRequest> _archiveRequests = [];
    private int _lastArchiveRequest;
    /// <summary>Wie weit zurück ein Fenster schon geladen ist, mit Nummer -1, wenn es nichts Älteres mehr gibt.</summary>
    private readonly Dictionary<Conversation, (long Time, long Id)> _older = [];
    private readonly HashSet<Conversation> _loadingOlder = [];
    private bool _canLoadOlder;

    /// <summary>So lange darf das Modul für eine Antwort brauchen.</summary>
    internal TimeSpan ArchiveTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Ob der Bouncer ein durchsuchbares Archiv hat.</summary>
    public bool HasArchive { get; private set; }

    /// <summary>Die neuesten Nachrichten aus dem Archiv, die alle Wörter enthalten.</summary>
    public async Task<List<ArchiveHit>> SearchArchiveAsync(string query, int limit, CancellationToken cancel)
    {
        var words = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Take(MaxSearchWords).ToArray();
        if (words.Length == 0) return [];
        return (await AskArchiveAsync(id => $"SEARCH {id} {limit} * {string.Join(' ', words)}", cancel))?.Hits ?? [];
    }

    /// <summary>Ein Treffer mit den Zeilen davor und danach, die ältesten zuerst.</summary>
    public async Task<List<ArchiveHit>> ArchiveContextAsync(long id, CancellationToken cancel = default) =>
        (await AskArchiveAsync(request => $"AROUND {request} {id}", cancel))?.Hits ?? [];

    /// <summary>Ob beim Zurückblättern noch etwas aus dem Archiv kommen kann.</summary>
    public bool HasOlder(Conversation conversation) => !_canLoadOlder ? HasOlderHistory(conversation)
        : _registered && conversation.Kind is ConversationKind.Channel or ConversationKind.Query
        && !(_older.TryGetValue(conversation, out var at) && at.Id < 0 && conversation.Lines.Count > 0);

    /// <summary>Stellt ältere Nachrichten aus dem Archiv an den Anfang des Verlaufs. Sie lösen nichts aus.</summary>
    /// <returns>Wie viele Zeilen dazugekommen sind.</returns>
    public async Task<int> LoadOlderAsync(Conversation conversation)
    {
        if (!HasOlder(conversation) || !_loadingOlder.Add(conversation)) return 0;
        try
        {
            if (!_canLoadOlder) return await LoadOlderHistoryAsync(conversation);
            // Nach /clear beginnt das Fenster wieder bei den neuesten.
            if (conversation.Lines.Count == 0) _older.Remove(conversation);
            if (!_older.TryGetValue(conversation, out var cursor))
            {
                var first = conversation.Lines.FirstOrDefault(l => l.Kind is LineKind.Message or LineKind.OwnMessage or LineKind.Action or LineKind.Notice);
                var time = first is null ? DateTime.Now + _clockOffset : first.IsReplayed ? first.Time : first.Time + _clockOffset;
                // Etwas Überlappung, was doppelt kommt, wird unten erkannt.
                cursor = (new DateTimeOffset(time + SameMoment).ToUnixTimeMilliseconds(), long.MaxValue);
            }
            // Eine Seite kann ganz aus Zeilen bestehen, die schon dastehen.
            for (var page = 0; page < 5; page++)
            {
                var answer = await AskArchiveAsync(id => $"BEFORE {id} {OlderPage} {conversation.Name} {cursor.Time} {cursor.Id}", default);
                if (answer is null || conversation.Lines.Count + answer.Hits.Count > Conversation.MaxLines) return 0;
                if (answer.Hits.Count > 0) cursor = (answer.Hits[^1].BouncerTime, answer.Hits[^1].Id);
                _older[conversation] = answer.More && answer.Hits.Count > 0 ? cursor : (cursor.Time, -1);
                var added = Prepend(conversation, answer.Hits);
                if (added > 0 || !answer.More || answer.Hits.Count == 0) return added;
            }
            return 0;
        }
        finally { _loadingOlder.Remove(conversation); }
    }

    private int Prepend(Conversation conversation, List<ArchiveHit> newestFirst)
    {
        var shown = conversation.Lines.Take(ComparedLines).ToList();
        var lines = new List<ChatLine>();
        foreach (var hit in Enumerable.Reverse(newestFirst))
        {
            var time = DateTimeOffset.FromUnixTimeMilliseconds(hit.BouncerTime).LocalDateTime;
            // Was live ankam, trägt die Zeit dieses Rechners.
            if (shown.Any(l => l.Nick == hit.Nick && l.Text == hit.Message && (l.Time - (l.IsReplayed ? time : hit.Time)).Duration() <= SameMoment)) continue;
            var kind = hit.Kind == LineKind.Message && IsMe(hit.Nick) ? LineKind.OwnMessage : hit.Kind;
            lines.Add(new(kind, hit.Nick, hit.Message) { Time = time, IsReplayed = true });
        }
        conversation.Prepend(lines);
        return lines.Count;
    }

    /// <returns>Null, wenn es kein Archiv gibt oder es nicht rechtzeitig antwortet.</returns>
    private async Task<ArchiveAnswer?> AskArchiveAsync(Func<int, string> command, CancellationToken cancel)
    {
        if (!HasArchive || !_registered) return null;
        var id = ++_lastArchiveRequest;
        var request = _archiveRequests[id] = new();
        try
        {
            var line = $"PRIVMSG {ReadModule} :{command(id)}";
            // Zum Bouncer, nicht ins Netz: der Flutschutz würde nur die Suche bremsen.
            if (Encoding.UTF8.GetByteCount(line) > IrcConnection.MaxLineBytes) return null;
            await SendAsync(line, urgent: true);
            return await request.Done.Task.WaitAsync(ArchiveTimeout, cancel);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or InvalidOperationException or ObjectDisposedException) { return null; }
        finally { _archiveRequests.Remove(id); }
    }

    /// <summary>"HIT anfrage id zeit gespräch nick art text" oder "END anfrage mehr".</summary>
    private void OnArchiveReply(string reply)
    {
        var words = reply.Split(' ', 8);
        if (words.Length < 2 || !int.TryParse(words[1], out var number) || !_archiveRequests.TryGetValue(number, out var request)) return;
        if (words[0] == "END")
        {
            request.Done.TrySetResult(new(request.Hits, words.Length > 2 && words[2] == "1"));
            return;
        }
        if (words.Length < 8 || !long.TryParse(words[2], CultureInfo.InvariantCulture, out var id)
            || !long.TryParse(words[3], CultureInfo.InvariantCulture, out var ms) || ms is <= 0 or >= 32503680000000) return;
        // Der Bouncer hat seine eigene Uhr.
        var time = DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime - _clockOffset;
        var kind = words[6] switch { "action" => LineKind.Action, "notice" => LineKind.Notice, _ => LineKind.Message };
        request.Hits.Add(new(id, time, words[4], ChatLog.Format(new ChatLine(kind, words[5], words[7])), kind, words[5], words[7], ms));
    }

    private void ResetArchive()
    {
        HasArchive = _canLoadOlder = false;
        _older.Clear();
        foreach (var request in _archiveRequests.Values) request.Done.TrySetResult(null);
    }
}

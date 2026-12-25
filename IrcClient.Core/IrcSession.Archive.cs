using System.Globalization;
using System.Text;

namespace IrcClient.Core;

/// <param name="Id">Nummer im Archiv, damit holt <see cref="IrcSession.ArchiveContextAsync"/> die Zeilen davor und danach.</param>
/// <param name="Time">Ortszeit nach der Uhr dieses Rechners.</param>
/// <param name="Window">Channel oder Gesprächspartner.</param>
/// <param name="Text">Wie eine Zeile im Log: "&lt;nick&gt; text".</param>
public sealed record ArchiveHit(long Id, DateTime Time, string Window, string Text);

/// <summary>
/// Langzeitarchiv des ZNC-Moduls "modernirc". Fragen und Antworten sind private Nachrichten an das Modul,
/// der Bouncer reicht sie nicht ans Netz weiter.
/// </summary>
public sealed partial class IrcSession
{
    private const int MaxSearchWords = 10;

    private sealed class ArchiveRequest
    {
        public readonly List<ArchiveHit> Hits = [];
        public readonly TaskCompletionSource<List<ArchiveHit>> Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private readonly Dictionary<int, ArchiveRequest> _archiveRequests = [];
    private int _lastArchiveRequest;

    /// <summary>So lange darf das Modul für eine Antwort brauchen.</summary>
    internal TimeSpan ArchiveTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Ob der Bouncer ein durchsuchbares Archiv hat.</summary>
    public bool HasArchive { get; private set; }

    /// <summary>Die neuesten Nachrichten aus dem Archiv, die alle Wörter enthalten.</summary>
    public Task<List<ArchiveHit>> SearchArchiveAsync(string query, int limit, CancellationToken cancel)
    {
        var words = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Take(MaxSearchWords).ToArray();
        return words.Length == 0 ? Task.FromResult(new List<ArchiveHit>())
            : AskArchiveAsync(id => $"SEARCH {id} {limit} * {string.Join(' ', words)}", cancel);
    }

    /// <summary>Ein Treffer mit den Zeilen davor und danach, die ältesten zuerst.</summary>
    public Task<List<ArchiveHit>> ArchiveContextAsync(long id, CancellationToken cancel = default) =>
        AskArchiveAsync(request => $"AROUND {request} {id}", cancel);

    /// <returns>Leer, wenn es kein Archiv gibt oder es nicht rechtzeitig antwortet.</returns>
    private async Task<List<ArchiveHit>> AskArchiveAsync(Func<int, string> command, CancellationToken cancel)
    {
        if (!HasArchive || !_registered) return [];
        var id = ++_lastArchiveRequest;
        var request = _archiveRequests[id] = new();
        try
        {
            var line = $"PRIVMSG {ReadModule} :{command(id)}";
            // Zum Bouncer, nicht ins Netz: der Flutschutz würde nur die Suche bremsen.
            if (Encoding.UTF8.GetByteCount(line) > IrcConnection.MaxLineBytes) return [];
            await SendAsync(line, urgent: true);
            return await request.Done.Task.WaitAsync(ArchiveTimeout, cancel);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or InvalidOperationException or ObjectDisposedException) { return []; }
        finally { _archiveRequests.Remove(id); }
    }

    /// <summary>"HIT anfrage id zeit gespräch nick art text" oder "END anfrage mehr".</summary>
    private void OnArchiveReply(string reply)
    {
        var words = reply.Split(' ', 8);
        if (words.Length < 2 || !int.TryParse(words[1], out var number) || !_archiveRequests.TryGetValue(number, out var request)) return;
        if (words[0] == "END")
        {
            request.Done.TrySetResult(request.Hits);
            return;
        }
        if (words.Length < 8 || !long.TryParse(words[2], CultureInfo.InvariantCulture, out var id)
            || !long.TryParse(words[3], CultureInfo.InvariantCulture, out var ms) || ms is <= 0 or >= 32503680000000) return;
        // Der Bouncer hat seine eigene Uhr.
        var time = DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime - _clockOffset;
        var kind = words[6] switch { "action" => LineKind.Action, "notice" => LineKind.Notice, _ => LineKind.Message };
        request.Hits.Add(new(id, time, words[4], ChatLog.Format(new ChatLine(kind, words[5], words[7]))));
    }

    private void ResetArchive()
    {
        HasArchive = false;
        foreach (var request in _archiveRequests.Values) request.Done.TrySetResult([]);
    }
}

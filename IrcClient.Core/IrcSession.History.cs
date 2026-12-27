using System.Globalization;

namespace IrcClient.Core;

/// <summary>
/// Verlauf und Lesestand nach den IRCv3-Entwürfen draft/chathistory und draft/read-marker (z. B. soju, Ergo, modern-irc-bouncer).
/// Mit chathistory liefert der Server Verpasstes nicht mehr von selbst nach, der Client holt es sich.
/// </summary>
public sealed partial class IrcSession
{
    private const string History = "draft/chathistory", ReadMarker = "draft/read-marker";
    private const string HistoryStamp = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";
    private const int HistoryPage = 100;
    private const int MaxHistoryTargets = 50;
    /// <summary>So weit zurück werden beim ersten Verbinden private Chats gesucht.</summary>
    private static readonly TimeSpan FirstLookBack = TimeSpan.FromDays(3);

    /// <summary>Die Zeilen eines laufenden BATCH. Sie werden am Ende gemeinsam nach ihrer Zeit einsortiert.</summary>
    private sealed class HistoryBatch(string target, TaskCompletionSource<bool>? older)
    {
        public readonly string Target = target;
        public readonly TaskCompletionSource<bool>? Older = older;
        public readonly List<(Conversation Window, ChatLine Line)> Lines = [];
        public bool IsEnd;
    }

    private readonly Dictionary<string, HistoryBatch> _batches = [];
    /// <summary>Offene Anfragen je Ziel in der Reihenfolge, in der der Server antwortet. Gesetzt ist, was beim Zurückblättern wartet.</summary>
    private readonly Dictionary<string, Queue<TaskCompletionSource<bool>?>> _historyRequests = [];
    private readonly Dictionary<string, DateTimeOffset> _markers = [];
    private readonly HashSet<Conversation> _noOlder = [];
    private HistoryBatch? _collecting;
    private bool _askedTargets;
    private DateTimeOffset? _lastConnected;

    private void ResetHistory()
    {
        foreach (var waiting in _historyRequests.Values.SelectMany(q => q).Concat(_batches.Values.Select(b => b.Older))) waiting?.TrySetResult(false);
        _historyRequests.Clear();
        _batches.Clear();
        _markers.Clear();
        _noOlder.Clear();
        _collecting = null;
        _askedTargets = false;
    }

    /// <summary>Hält eine Zeile zurück, solange sie zu einem Verlaufs-BATCH gehört.</summary>
    internal bool Collect(Conversation window, ChatLine line)
    {
        if (_collecting is not { } batch || window == Status) return false;
        batch.Lines.Add((window, line));
        return true;
    }

    private void OnBatch(IrcMessage m)
    {
        if (m[0].StartsWith('+'))
        {
            if (m[1] is not ("chathistory" or "draft/chathistory-targets") || !Has(History)) return;
            var target = m[1] == "chathistory" ? m[2] : "";
            TaskCompletionSource<bool>? older = null;
            if (target.Length > 0 && _historyRequests.TryGetValue(Features.Fold(target), out var queue) && queue.Count > 0) older = queue.Dequeue();
            _batches[m[0][1..]] = new(target, older) { IsEnd = m.Tags.ContainsKey("draft/chathistory-end") };
        }
        else if (m[0].StartsWith('-') && _batches.Remove(m[0][1..], out var batch))
        {
            foreach (var group in batch.Lines.GroupBy(l => l.Window)) Insert(group.Key, group.Select(l => l.Line).ToList(), older: batch.Older is not null);
            if (batch.Older is { } waiting)
            {
                if ((batch.IsEnd || batch.Lines.Count == 0) && Find(batch.Target) is { } window) _noOlder.Add(window);
                waiting.TrySetResult(true);
            }
        }
    }

    private void Insert(Conversation window, List<ChatLine> lines, bool older)
    {
        var added = window.Merge(lines, older);
        if (!older) foreach (var line in added) RaiseLineAdded(window, line);
        if (_markers.TryGetValue(Features.Fold(window.Name), out var until)) ApplyMarker(window.Name, until);
    }

    private static string Stamp(DateTimeOffset time) => "timestamp=" + time.UtcDateTime.ToString(HistoryStamp, CultureInfo.InvariantCulture);

    /// <summary>Die Zeit einer Zeile nach der Uhr des Servers.</summary>
    private DateTimeOffset ServerTimeOf(ChatLine line) => line.ServerTime ?? new DateTimeOffset(line.IsReplayed ? line.Time : line.Time + _clockOffset);

    private int PageSize(int wanted) => Features.HistoryLimit > 0 ? Math.Min(wanted, Features.HistoryLimit) : wanted;

    private static bool IsChatLine(ChatLine line) => line.Kind is LineKind.Message or LineKind.OwnMessage or LineKind.Action or LineKind.Notice;

    private void AskHistory(string target, TaskCompletionSource<bool>? older, string command)
    {
        var key = Features.Fold(target);
        if (!_historyRequests.TryGetValue(key, out var queue)) _historyRequests[key] = queue = new();
        queue.Enqueue(older);
        Post(command);
    }

    /// <summary>Holt nach, was seit der letzten bekannten Zeile geschrieben wurde, sonst die neuesten Nachrichten.</summary>
    private void AskLatest(string target)
    {
        if (!Has(History)) return;
        var last = Find(target)?.Lines.LastOrDefault(IsChatLine);
        var since = last is null ? "*" : Stamp(ServerTimeOf(last) - SameMoment);
        AskHistory(target, null, $"CHATHISTORY LATEST {target} {since} {PageSize(last is null ? HistoryPage : 2 * HistoryPage)}");
    }

    /// <summary>Private Chats mit Verpasstem kennt der Client noch nicht, er fragt den Server danach.</summary>
    private void AskTargets()
    {
        if (!Has(History) || _askedTargets) return;
        _askedTargets = true;
        var now = DateTimeOffset.UtcNow + _clockOffset;
        var since = _lastConnected is { } last ? last - SameMoment : now - FirstLookBack;
        Post($"CHATHISTORY TARGETS {Stamp(since)} {Stamp(now + ClockTolerance)} {PageSize(MaxHistoryTargets)}");
    }

    private void OnHistoryTarget(IrcMessage m)
    {
        if (m[0] != "TARGETS" || !Has(History)) return;
        var target = m[1];
        if (target.Length == 0 || target.StartsWith('*') || Features.IsChannel(target) || IsMe(target) || _ignored.Any(i => Features.Same(i, target))) return;
        if (Has(ReadMarker)) Post($"MARKREAD {target}");
        AskLatest(target);
    }

    private bool HasOlderHistory(Conversation conversation) => Has(History) && _registered && !_noOlder.Contains(conversation)
        && conversation.Kind is ConversationKind.Channel or ConversationKind.Query;

    private async Task<int> LoadOlderHistoryAsync(Conversation conversation)
    {
        var first = conversation.Lines.FirstOrDefault(IsChatLine);
        var before = first?.MessageId is { } id && Features.HistoryByMessageId ? "msgid=" + id : Stamp(first is null ? DateTimeOffset.UtcNow + _clockOffset : ServerTimeOf(first));
        var count = conversation.Lines.Count;
        var waiting = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        AskHistory(conversation.Name, waiting, $"CHATHISTORY BEFORE {conversation.Name} {before} {PageSize(HistoryPage)}");
        try { await waiting.Task.WaitAsync(ArchiveTimeout); }
        catch (TimeoutException) { return 0; }
        var added = conversation.Lines.Count - count;
        if (added == 0) _noOlder.Add(conversation);
        return added;
    }

    /// <summary>"MARKREAD ziel timestamp=…", vom Server nach dem Beitreten und wenn ein anderes Gerät gelesen hat.</summary>
    private void OnMarkRead(IrcMessage m)
    {
        if (!m[1].StartsWith("timestamp=", StringComparison.Ordinal)
            || !DateTimeOffset.TryParse(m[1]["timestamp=".Length..], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var until)) return;
        _markers[Features.Fold(m[0])] = until;
        ApplyMarker(m[0], until);
    }

    private void ApplyMarker(string target, DateTimeOffset until)
    {
        Find(target)?.MarkRead(line => ServerTimeOf(line) <= until);
        ReadElsewhere?.Invoke(target, until.LocalDateTime);
    }

    /// <returns>Ob der Lesestand über MARKREAD läuft.</returns>
    private bool ReportMarker(Conversation conversation, ChatLine line)
    {
        if (!Has(ReadMarker)) return false;
        Post($"MARKREAD {conversation.Name} {Stamp(ServerTimeOf(line))}");
        return true;
    }
}

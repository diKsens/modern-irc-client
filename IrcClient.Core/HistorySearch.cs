using System.Globalization;

namespace IrcClient.Core;

/// <param name="Line">Die Zeile im offenen Chat, null bei Treffern aus den Logdateien und dem Archiv.</param>
/// <param name="Path">Die Logdatei, null bei Treffern aus offenen Chats.</param>
/// <param name="Row">Die Zeilennummer in der Logdatei oder die Nummer im Archiv.</param>
/// <param name="Archive">Die Verbindung zum Bouncer bei Treffern aus seinem Archiv.</param>
public sealed record HistoryHit(string Network, string Window, DateTime Time, string Text, Conversation? Conversation = null, ChatLine? Line = null, string? Path = null, long Row = 0, IrcSession? Archive = null);

/// <summary>Durchsucht offene Chats und die gespeicherten Logs, neueste Treffer zuerst.</summary>
public static class HistorySearch
{
    private const int TimeLength = 11; // "[HH:mm:ss] "

    /// <param name="open">Momentaufnahme der offenen Chats, im UI-Thread erstellt.</param>
    public static async Task<List<HistoryHit>> RunAsync(string logRoot, IReadOnlyList<(Conversation Conversation, string Network, string Window, ChatLine[] Lines)> open,
        string query, int limit, CancellationToken cancel)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return [];

        var hits = new List<HistoryHit>();
        foreach (var (conversation, network, window, lines) in open)
        {
            cancel.ThrowIfCancellationRequested();
            var found = 0;
            for (var i = lines.Length - 1; i >= 0 && found < limit; i--)
            {
                var line = lines[i];
                if (line.Kind is LineKind.Event or LineKind.Info or LineKind.Error) continue;
                var text = ChatLog.Format(line);
                if (!Matches(text, words)) continue;
                hits.Add(new(network, window, line.Time, text, conversation, line));
                found++;
            }
        }

        // Offene Chats stehen auch im Log. Dort zählt nur, was nicht schon gefunden ist.
        var known = hits.Select(h => Key(ChatLog.SafeName(h.Network), ChatLog.SafeName(h.Window), h.Time, h.Text)).ToHashSet();
        var fromLogs = 0;
        foreach (var day in LogFiles(logRoot).GroupBy(f => f.Day).OrderByDescending(g => g.Key))
        {
            if (fromLogs >= limit) break;
            foreach (var (path, date) in day)
            {
                cancel.ThrowIfCancellationRequested();
                var window = Directory.GetParent(path)!;
                string[] rows;
                try { rows = await ReadAsync(path, cancel); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
                for (var i = 0; i < rows.Length; i++)
                {
                    if (!TryParse(rows[i], date, out var time, out var text) || text.StartsWith("*** ") || !Matches(text, words)) continue;
                    if (known.Contains(Key(window.Parent!.Name, window.Name, time, text))) continue;
                    hits.Add(new(Uri.UnescapeDataString(window.Parent!.Name), Uri.UnescapeDataString(window.Name), time, text, Path: path, Row: i));
                    fromLogs++;
                }
            }
        }
        return [.. hits.OrderByDescending(h => h.Time).Take(limit)];
    }

    /// <summary>So weit dürfen die Zeiten derselben Nachricht in Log und Archiv auseinanderliegen.</summary>
    private static readonly TimeSpan SameMoment = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Ergänzt Treffer aus den Archiven der Bouncer. Was schon dasteht, erscheint nicht doppelt.
    /// Gehört in den UI-Thread, denn die Verbindungen leben dort.
    /// </summary>
    public static async Task<List<HistoryHit>> WithArchivesAsync(Task<List<HistoryHit>> local, IReadOnlyList<IrcSession> sessions,
        string query, int limit, CancellationToken cancel)
    {
        var asked = sessions.Where(s => s.HasArchive).Select(s => (Session: s, Hits: s.SearchArchiveAsync(query, limit, cancel))).ToList();
        var hits = await local;
        if (asked.Count == 0) return hits;

        var known = hits.ToLookup(h => (ChatLog.SafeName(h.Network), ChatLog.SafeName(h.Window), h.Text), h => h.Time);
        var all = new List<HistoryHit>(hits);
        foreach (var (session, answer) in asked)
        {
            var network = session.Status.Name;
            all.AddRange((await answer)
                .Where(a => !known[(ChatLog.SafeName(network), ChatLog.SafeName(a.Window), a.Text)].Any(t => (t - a.Time).Duration() <= SameMoment))
                .Select(a => new HistoryHit(network, a.Window, a.Time, a.Text, Row: a.Id, Archive: session)));
        }
        return [.. all.OrderByDescending(h => h.Time).Take(limit)];
    }

    /// <summary>Sucht eine gemerkte Zeile im Log ihres Tages.</summary>
    public static async Task<HistoryHit> LocateAsync(string logRoot, SavedLine saved)
    {
        var hit = new HistoryHit(saved.Network, saved.Window, saved.Time, saved.Text);
        var path = Path.Combine(logRoot, ChatLog.SafeName(saved.Network), ChatLog.SafeName(saved.Window), $"{saved.Time:yyyy-MM-dd}.log");
        if (!File.Exists(path)) return hit;
        var row = Array.IndexOf(await ReadAsync(path, default), $"[{saved.Time:HH:mm:ss}] {saved.Text}");
        return row < 0 ? hit : hit with { Path = path, Row = row };
    }

    /// <summary>Die Zeilen rund um einen Treffer aus dem Log oder dem Archiv.</summary>
    public static async Task<List<HistoryHit>> ContextAsync(HistoryHit hit, int around = 20)
    {
        if (hit.Archive is { } session)
        {
            var lines = await session.ArchiveContextAsync(hit.Row);
            return lines.Count == 0 ? [hit] : [.. lines.Select(l => hit with { Time = l.Time, Text = l.Text, Row = l.Id })];
        }
        if (hit.Path is not { } path) return [hit];
        var rows = await ReadAsync(path, default);
        var result = new List<HistoryHit>();
        var at = (int)hit.Row;
        for (var i = Math.Max(0, at - around); i <= Math.Min(rows.Length - 1, at + around); i++)
            if (TryParse(rows[i], hit.Time.Date, out var time, out var text)) result.Add(hit with { Time = time, Text = text, Row = i });
        return result;
    }

    private static (string, string, long, string) Key(string network, string window, DateTime time, string text) => (network, window, time.Ticks / TimeSpan.TicksPerSecond, text);

    private static bool Matches(string text, string[] words) => words.All(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));

    internal static bool TryParse(string row, DateTime day, out DateTime time, out string text)
    {
        time = day;
        text = "";
        if (row.Length <= TimeLength || row[0] != '[' || !TimeSpan.TryParseExact(row.AsSpan(1, 8), @"hh\:mm\:ss", CultureInfo.InvariantCulture, out var clock)) return false;
        time = day + clock;
        text = row[TimeLength..];
        return true;
    }

    internal static List<(string Path, DateTime Day)> LogFiles(string root)
    {
        var files = new List<(string, DateTime)>();
        if (!Directory.Exists(root)) return files;
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true };
        foreach (var path in Directory.EnumerateFiles(root, "*.log", options))
            if (DateTime.TryParseExact(Path.GetFileNameWithoutExtension(path), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
                && Path.GetRelativePath(root, path).Split(Path.DirectorySeparatorChar).Length == 3) files.Add((path, day));
        return files;
    }

    // Der Client schreibt vielleicht gerade in dieselbe Datei.
    internal static async Task<string[]> ReadAsync(string path, CancellationToken cancel)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return (await reader.ReadToEndAsync(cancel)).Split(["\r\n", "\n"], StringSplitOptions.None);
    }
}

namespace IrcClient.Core;

public enum MediaKind { Image, Video, Link, File }

/// <param name="Source">Die Nachricht mit dem Link, im offenen Chat oder im Log.</param>
public sealed record MediaItem(Uri Link, MediaKind Kind, string Nick, HistoryHit Source);

/// <summary>Sammelt alle Links eines Channels aus dem offenen Chat und seinen Logdateien.</summary>
public static class MediaGallery
{
    private static readonly HashSet<string> Images = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".gif", ".webp" };
    private static readonly HashSet<string> Videos = new(StringComparer.OrdinalIgnoreCase) { ".mp4", ".webm", ".mov", ".mkv", ".m4v" };

    private static readonly HashSet<string> Files = new(StringComparer.OrdinalIgnoreCase)
    {
        ".7z", ".zip", ".rar", ".tar", ".gz", ".bz2", ".xz", ".zst", ".pdf", ".doc", ".docx", ".odt", ".rtf", ".xls", ".xlsx", ".ods", ".csv",
        ".ppt", ".pptx", ".odp", ".txt", ".log", ".md", ".json", ".xml", ".yaml", ".yml", ".patch", ".diff", ".epub",
        ".mp3", ".ogg", ".opus", ".flac", ".wav", ".m4a", ".aac", ".bmp", ".tif", ".tiff", ".svg", ".psd",
        ".exe", ".msi", ".apk", ".appimage", ".deb", ".rpm", ".dmg", ".iso", ".img", ".bin", ".jar", ".torrent", ".sh", ".ps1", ".bat", ".sxcu",
    };

    /// <summary>Die Art, soweit man sie dem Link ansieht. Dafür wird nichts abgerufen.</summary>
    public static MediaKind Classify(Uri link)
    {
        if (LinkPreviewLoader.IsYouTube(link)) return MediaKind.Video;
        var extension = Path.GetExtension(link.AbsolutePath);
        return Images.Contains(extension) ? MediaKind.Image : Videos.Contains(extension) ? MediaKind.Video
            : Files.Contains(extension) ? MediaKind.File : MediaKind.Link;
    }

    /// <summary>Jeder Link einmal, mit seiner neuesten Nennung, neueste zuerst.</summary>
    /// <param name="logRoot">Der Log-Ordner.</param>
    /// <param name="open">Momentaufnahme der Zeilen im offenen Chat, im UI-Thread erstellt.</param>
    /// <param name="limit">Höchstzahl der Links.</param>
    public static async Task<List<MediaItem>> CollectAsync(string logRoot, Conversation conversation, string network, string window, ChatLine[] open,
        int limit, CancellationToken cancel)
    {
        var found = new Dictionary<string, MediaItem>(StringComparer.Ordinal);

        void Add(string nick, string text, HistoryHit source)
        {
            foreach (var link in IrcText.Parse(Embedded.ParseReply(text)?.Body ?? text).Select(s => s.Link))
                if (link is { Host.Length: > 0, UserInfo: "" } && found.Count < limit)
                    found.TryAdd(link.AbsoluteUri, new(link, Classify(link), nick, source));
        }

        for (var i = open.Length - 1; i >= 0; i--)
        {
            var line = open[i];
            // Links aus verschlüsselten Nachrichten tauchen hier nicht auf.
            if (line.IsEncrypted || line.Kind is not (LineKind.Message or LineKind.OwnMessage or LineKind.Action or LineKind.Notice)) continue;
            Add(line.Nick, line.Text, new(network, window, line.Time, ChatLog.Format(line), conversation, line));
        }

        var folder = Path.Combine(logRoot, ChatLog.SafeName(network), ChatLog.SafeName(window));
        foreach (var (path, date) in HistorySearch.LogFiles(logRoot).Where(f => Path.GetDirectoryName(f.Path) == folder).OrderByDescending(f => f.Day))
        {
            cancel.ThrowIfCancellationRequested();
            if (found.Count >= limit) break;
            string[] rows;
            try { rows = await HistorySearch.ReadAsync(path, cancel); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            for (var i = rows.Length - 1; i >= 0; i--)
                if (rows[i].Contains("://") && HistorySearch.TryParse(rows[i], date, out var time, out var text) && Split(text) is var (nick, message))
                    Add(nick, message, new(network, window, time, text, Path: path, Row: i));
        }
        return [.. found.Values.OrderByDescending(m => m.Source.Time)];
    }

    /// <summary>Trennt eine Logzeile in Nick und Nachricht. Meldungen wie Themenwechsel liefern null.</summary>
    private static (string Nick, string Message)? Split(string text)
    {
        var (start, end) = text switch
        {
            ['<', ..] => (1, "> "),
            ['-', ..] => (1, "- "),
            ['*', ' ', ..] => (2, " "),
            _ => (0, ""),
        };
        if (end.Length == 0) return null;
        var at = text.IndexOf(end, start, StringComparison.Ordinal);
        return at < 0 ? null : (text[start..at], text[(at + end.Length)..]);
    }
}

using System.Diagnostics;
using System.Net.Sockets;
using System.Text;

namespace IrcClient.Core;

/// <summary>
/// Merkt sich für den Fehlerbericht, was zuletzt schiefging. Damit weder Chats noch Passwörter hineingeraten, kommen nur
/// feste Texte, Zahlen und Namen aus dem Programm hinein, nie die Meldung eines Fehlers oder etwas, das ein Server oder Skript schreibt.
/// </summary>
public static class ProblemLog
{
    private const int MaxEntries = 100, MaxFrames = 20;
    private const string CrashFile = "letzter-fehler.txt", NewMarker = "letzter-fehler.neu";
    private static readonly TimeSpan CrashAge = TimeSpan.FromDays(14);
    private static readonly string[] KnownCode = ["IrcClient.", "System.", "Microsoft.", "Uno.", "SkiaSharp.", "IronPython.", "Jint.", "Velopack."];
    private static readonly Queue<string> Recent = new();

    public static IReadOnlyList<string> Entries
    {
        get { lock (Recent) return [.. Recent]; }
    }

    /// <param name="what">Darf nichts enthalten, was der Nutzer oder die Gegenseite geschrieben hat.</param>
    public static void Note(string what)
    {
        lock (Recent)
        {
            Recent.Enqueue($"{DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} {what}");
            while (Recent.Count > MaxEntries) Recent.Dequeue();
        }
    }

    public static void Error(string where, Exception error) => Note($"{where}: {Describe(error)}");

    /// <summary>Fehlertyp, Fehlernummer und Aufrufstellen. Die Meldung bleibt weg: Darin stehen Adressen, Pfade mit Benutzernamen oder Text.</summary>
    public static string Describe(Exception error)
    {
        var text = new StringBuilder();
        var depth = 0;
        for (var current = error; current is not null && depth < 4; current = current.InnerException, depth++)
        {
            if (depth > 0) text.Append("\n  < ");
            var type = current.GetType().FullName ?? "";
            text.Append(IsKnown(type) ? type : "?").Append($" (0x{current.HResult:X8}");
            if (current is SocketException socket) text.Append($", {socket.SocketErrorCode}");
            text.Append(')');
            foreach (var frame in new StackTrace(current, fNeedFileInfo: false).GetFrames().Take(MaxFrames))
                if (frame.GetMethod() is { DeclaringType.FullName: { } owner } method && IsKnown(owner))
                    text.Append($"\n    {owner}.{method.Name}");
        }
        return text.ToString();

        static bool IsKnown(string name) => KnownCode.Any(p => name.StartsWith(p, StringComparison.Ordinal));
    }

    /// <summary>Schreibt einen unbehandelten Fehler sofort auf die Platte, weil sich der Client danach beenden kann.</summary>
    public static void Crash(string folder, Exception error)
    {
        Error(T("Unbehandelter Fehler"), error);
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, CrashFile), string.Join('\n', Entries));
            File.WriteAllText(Path.Combine(folder, NewMarker), "");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Ob es seit dem letzten Aufruf einen unbehandelten Fehler gab.</summary>
    public static bool TakeNewCrash(string folder)
    {
        var marker = Path.Combine(folder, NewMarker);
        try
        {
            if (!File.Exists(marker)) return false;
            File.Delete(marker);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <returns>Was beim letzten unbehandelten Fehler festgehalten wurde, null nach zwei Wochen.</returns>
    public static string? LastCrash(string folder)
    {
        var path = Path.Combine(folder, CrashFile);
        try
        {
            return File.Exists(path) && DateTime.UtcNow - File.GetLastWriteTimeUtc(path) < CrashAge ? File.ReadAllText(path) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }
}

using System.Text;
using System.Threading.Channels;

namespace IrcClient.Core;

/// <summary>Schreibt Channels und private Chats als Textdateien: Netz/Fenster/2026-12-31.log.</summary>
public sealed class ChatLog : IAsyncDisposable
{
    private readonly string _root;
    private readonly Channel<(string Path, string Line)> _queue = Channel.CreateUnbounded<(string, string)>(new() { SingleReader = true });
    private readonly Task _writer;

    public ChatLog(string root)
    {
        _root = root;
        _writer = Task.Run(WriteAsync);
    }

    /// <summary>Meldet den ersten Fehler, z. B. einen vollen Datenträger. Kommt nicht im UI-Thread.</summary>
    public event Action<string>? Failed;

    public void Write(string network, string window, ChatLine line)
    {
        var path = Path.Combine(_root, SafeName(network), SafeName(window), $"{line.Time:yyyy-MM-dd}.log");
        _queue.Writer.TryWrite((path, $"[{line.Time:HH:mm:ss}] {Format(line)}"));
    }

    internal static string Format(ChatLine line)
    {
        var text = IrcText.Strip(line.Text);
        return line.Kind switch
        {
            LineKind.Message or LineKind.OwnMessage => $"<{line.Nick}> {text}",
            LineKind.Action => $"* {line.Nick} {text}",
            LineKind.Notice => $"-{line.Nick}- {text}",
            _ => $"*** {text}",
        };
    }

    /// <summary>Namen kommen aus dem Netz und dürfen nie aus dem Log-Ordner herausführen.</summary>
    internal static string SafeName(string name)
    {
        var safe = new StringBuilder();
        foreach (var c in name.ToLowerInvariant())
            safe.Append(c is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|' or '%' || char.IsControl(c) ? $"%{(int)c:x2}" : c);

        var result = safe.ToString().TrimEnd('.', ' ');
        if (result.Length > 100) result = result[..100];
        // Leere Namen, "..", und unter Windows reservierte Gerätenamen wie "con" entschärfen.
        var stem = result.Split('.')[0];
        var reserved = stem is "" or "con" or "prn" or "aux" or "nul" ||
                       (stem.Length == 4 && (stem.StartsWith("com") || stem.StartsWith("lpt")) && char.IsDigit(stem[3]));
        return reserved ? "_" + result : result;
    }

    private async Task WriteAsync()
    {
        var reported = false;
        await foreach (var first in _queue.Reader.ReadAllAsync())
        {
            var batch = new List<(string Path, string Line)> { first };
            while (batch.Count < 500 && _queue.Reader.TryRead(out var next)) batch.Add(next);

            foreach (var file in batch.GroupBy(b => b.Path))
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file.Key)!);
                    await File.AppendAllLinesAsync(file.Key, file.Select(b => b.Line));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    if (!reported) Failed?.Invoke(ex.Message);
                    reported = true;
                }
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _queue.Writer.TryComplete();
        await _writer;
    }
}

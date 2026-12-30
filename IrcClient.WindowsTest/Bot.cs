using System.Net.Sockets;
using System.Text;

namespace IrcClient.WindowsTest;

/// <summary>Die Gegenseite im Test: ein zweiter Nutzer, der alles mitschreibt, was er empfängt.</summary>
internal sealed class Bot : IDisposable
{
    private readonly TcpClient _tcp = new();
    private readonly StreamWriter _writer;
    private readonly List<string> _lines = [];

    public Bot(string nick, int port)
    {
        Nick = nick;
        _tcp.Connect("127.0.0.1", port);
        var stream = _tcp.GetStream();
        _writer = new StreamWriter(stream, new UTF8Encoding(false)) { NewLine = "\r\n", AutoFlush = true };
        new Thread(() => Read(new StreamReader(stream, Encoding.UTF8))) { IsBackground = true }.Start();
        Send("CAP REQ :message-tags server-time");
        Send($"NICK {nick}");
        Send($"USER {nick} 0 * :{nick}");
        Send("CAP END");
        Expect($" 001 {nick} ");
    }

    public string Nick { get; }

    public void Send(string line)
    {
        lock (_writer) _writer.WriteLine(line);
    }

    public void Say(string target, string text) => Send($"PRIVMSG {target} :{text}");

    /// <summary>Wartet auf eine Zeile, die den Text enthält.</summary>
    public string Expect(string part, int seconds = 20)
    {
        string? found = null;
        Wait.Until($"{Nick} empfängt „{part}“", () =>
        {
            lock (_lines) found = _lines.LastOrDefault(l => l.Contains(part, StringComparison.Ordinal));
            return found is not null;
        }, seconds);
        return found!;
    }

    private void Read(StreamReader reader)
    {
        try
        {
            while (reader.ReadLine() is { } line)
            {
                lock (_lines) _lines.Add(line);
                var at = line.IndexOf("PING ", StringComparison.Ordinal);
                if (at == 0) Send("PONG " + line[5..]);
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
    }

    public void Dispose() => _tcp.Dispose();
}

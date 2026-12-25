using System.Net;
using System.Net.Sockets;
using System.Text;

namespace IrcClient.Core.Tests;

/// <summary>Schutz vor fremden Eingaben, der zu keinem einzelnen Bereich gehört.</summary>
public class SafetyTests
{
    private static (IrcSession Session, List<string> Sent) Make()
    {
        var sent = new List<string>();
        return (new(new("irc.test", 6697, true, "erik")) { AllowLoopbackDcc = true, Outgoing = line => { sent.Add(line); return Task.CompletedTask; } }, sent);
    }

    private static async Task Receive(IrcSession session, params string[] lines)
    {
        foreach (var line in lines) await session.HandleAsync(IrcMessage.Parse(line)!);
    }

    [Fact]
    public async Task Passwords_for_services_are_neither_shown_nor_logged()
    {
        var (session, sent) = Make();
        await Receive(session, ":s 001 erik :Hi");
        var lines = new List<string>();
        session.LineAdded += (_, line) => lines.Add(line.Text);
        var query = session.OpenQuery("NickServ");
        await session.ExecuteAsync(query, "IDENTIFY geheim");
        await session.ExecuteAsync(session.Status, "/msg NickServ IDENTIFY geheim");
        await session.ExecuteAsync(session.Status, "/notice NickServ IDENTIFY geheim");
        await session.ExecuteAsync(query, "HELP");
        Assert.Equal(3, sent.Count(l => l.EndsWith(" :IDENTIFY geheim")));
        Assert.DoesNotContain(lines, l => l.Contains("geheim"));
        Assert.Contains("IDENTIFY …", lines);
        Assert.Equal("HELP", lines[^1]);
    }

    [Fact]
    public async Task Senseless_server_lines_do_not_end_the_connection()
    {
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var session = new IrcSession(new("127.0.0.1", ((IPEndPoint)server.LocalEndpoint).Port, false, "erik"));
        var running = session.RunAsync();
        using var client = await server.AcceptTcpClientAsync();
        await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes($":s 001 erik :Hi\r\nJOIN #a\r\nQUIT\r\nNICK x\r\nPING :{new string('a', 600)}\r\nPING :danach\r\n"));
        using var reader = new StreamReader(client.GetStream());
        string? line;
        do line = await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10));
        while (line is not null && line != "PONG :danach");
        Assert.Equal("PONG :danach", line);
        Assert.Single(session.Status.Lines, l => l.Text.Contains("fehlerhafte Zeile"));
        await session.QuitAsync();
        await running.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void Files_leave_through_scripts_only_after_asking() => UiThread.Run(async () =>
    {
        var file = Path.GetTempFileName();
        await File.WriteAllTextAsync(file, "privat");
        var (session, sent) = Make();
        await Receive(session, ":s 001 erik :Hi");
        sent.Clear();
        session.Script = Script.Parse($"alias schick {{ dcc send eve {file} }}");
        await session.ExecuteAsync(session.Status, "/schick");
        await session.ExecuteAsync(session.Status, $"/dcc send eve {file}", fromScript: true);
        Assert.Empty(sent);

        var asked = new List<(string, string)>();
        session.ConfirmScriptFile = (nick, path) => { asked.Add((nick, path)); return Task.FromResult(true); };
        await session.ExecuteAsync(session.Status, "/schick");
        Assert.Equal([("eve", file)], asked);
        Assert.Contains("DCC SEND", Assert.Single(sent));
        await session.ExecuteAsync(session.Status, $"/dcc send eve {file}"); // Vom Nutzer selbst getippt.
        Assert.Equal((1, 2), (asked.Count, sent.Count));
        foreach (var transfer in session.Transfers) transfer.Cancel();
        File.Delete(file);
    });

    [Theory]
    [InlineData("127.0.0.1", false, true)]
    [InlineData("192.0.2.7", false, false)]
    [InlineData("192.0.2.7", true, true)]
    public void Dcc_port_serves_only_the_invited_person(string host, bool confirms, bool gets) => UiThread.Run(async () =>
    {
        var file = Path.GetTempFileName();
        await File.WriteAllTextAsync(file, "nur für bob");
        using var free = new TcpListener(IPAddress.Loopback, 0);
        free.Start();
        var port = ((IPEndPoint)free.LocalEndpoint).Port;
        free.Stop();
        var (session, _) = Make();
        session.Dcc = new(Path.GetTempPath(), port, "127.0.0.1");
        session.ConfirmDccPeer = (_, _, _) => Task.FromResult(confirms);
        await Receive(session, ":s 001 erik :Hi", $":bob!b@{host} PRIVMSG erik :hallo");
        await session.SendFileAsync("bob", file);
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port);
        var buffer = new byte[100];
        var read = await client.GetStream().ReadAsync(buffer).AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(gets ? "nur für bob" : "", Encoding.UTF8.GetString(buffer, 0, read));
        Assert.Equal(gets ? DccState.Running : DccState.Waiting, session.Transfers[0].State); // Wer gemeint ist, kann sich noch melden.
        session.Transfers[0].Cancel();
        await UiThread.Until(() => IsFree(file)); // Nach dem Abbruch gibt der Client die Datei wieder frei.
        File.Delete(file);
    });

    private static bool IsFree(string file)
    {
        try
        {
            using var _ = File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return true;
        }
        catch (IOException) { return false; }
    }

    [Fact]
    public void Direction_marks_can_not_disguise_links() =>
        Assert.Equal("https://example.com/gpj.exe", IrcText.Strip("https://example.com/\u202Egpj.exe\u2066"));

    [Fact]
    public void Downloads_are_marked_on_windows()
    {
        if (!OperatingSystem.IsWindows()) return;
        var file = Path.GetTempFileName();
        IrcSession.MarkAsDownloaded(file);
        Assert.Contains("ZoneId=3", File.ReadAllText(file + ":Zone.Identifier"));
        File.Delete(file);
    }
}

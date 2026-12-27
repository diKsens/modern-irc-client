using System.Buffers.Binary;
using System.Net;

namespace IrcClient.Core.Tests;

public class DccTests
{
    /// <summary>Zwei Sitzungen, deren gesendete Zeilen direkt beim anderen ankommen.</summary>
    private static async Task<(IrcSession Anna, IrcSession Bob)> Pair(string folder, int annaPort, double resumeWait = 30)
    {
        IrcSession Make(string nick, int port) => new(new("irc.test", 6697, true, nick))
        {
            AllowLoopbackDcc = true, ConfirmDccPeer = (_, _, _) => Task.FromResult(true), ResumeWait = TimeSpan.FromSeconds(resumeWait), Dcc = new(folder, port, "127.0.0.1"),
        };
        var anna = Make("anna", annaPort);
        var bob = Make("bob", 0);
        void Wire(IrcSession from, IrcSession to, string nick) => from.Outgoing = async line =>
        {
            await Task.Yield();
            if (line.StartsWith("PRIVMSG")) await to.HandleAsync(IrcMessage.Parse($":{nick}!u@h {line}")!);
        };
        Wire(anna, bob, "anna");
        Wire(bob, anna, "bob");
        await anna.HandleAsync(IrcMessage.Parse(":s 001 anna :Hi")!);
        await bob.HandleAsync(IrcMessage.Parse(":s 001 bob :Hi")!);
        return (anna, bob);
    }

    private static void WithFolder(Func<string, Task> test)
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try { UiThread.Run(() => test(folder)); }
        finally { Directory.Delete(folder, true); }
    }

    private static int FreePort()
    {
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void File_arrives_unchanged_and_does_not_overwrite(bool active) => WithFolder(async folder =>
    {
        var (anna, bob) = await Pair(Path.Combine(folder, "in"), active ? FreePort() : 0);
        var data = new byte[1_500_000];
        Random.Shared.NextBytes(data);
        var source = Path.Combine(folder, "mein foto.png");
        await File.WriteAllBytesAsync(source, data);
        Directory.CreateDirectory(Path.Combine(folder, "in"));
        await File.WriteAllTextAsync(Path.Combine(folder, "in", "mein foto.png"), "alt");

        Assert.True(await anna.ExecuteAsync(anna.Status, $"/dcc send bob {source}"));
        await UiThread.Until(() => bob.Transfers.Count == 1);
        var incoming = bob.Transfers[0];
        Assert.Equal(("mein foto.png", (long)data.Length, DccState.Offered), (incoming.FileName, incoming.Size, incoming.State));
        await incoming.AcceptAsync();
        await UiThread.Until(() => incoming.State != DccState.Running && anna.Transfers[0].State is DccState.Done or DccState.Failed);

        Assert.Equal((DccState.Done, DccState.Done), (incoming.State, anna.Transfers[0].State));
        Assert.Equal("mein foto (1).png", Path.GetFileName(incoming.Path));
        Assert.Equal(data, await File.ReadAllBytesAsync(incoming.Path));
        Assert.Equal(2, Directory.GetFiles(Path.Combine(folder, "in")).Length);
    });

    [Fact]
    public void Chat_works_in_both_directions() => WithFolder(async folder =>
    {
        var (anna, bob) = await Pair(folder, 0);
        await anna.ExecuteAsync(anna.Status, "/dcc chat bob");
        await UiThread.Until(() => bob.Transfers.Count == 1);
        _ = bob.Transfers[0].AcceptAsync();
        await UiThread.Until(() => anna.Conversations.Count == 2 && bob.Conversations.Count == 2);
        await anna.ExecuteAsync(anna.Conversations[1], "Grüße 👋");
        await bob.ExecuteAsync(bob.Conversations[1], "/me winkt");
        await UiThread.Until(() => bob.Conversations[1].Lines.Any(l => l is { Nick: "anna", Text: "Grüße 👋" })
                                   && anna.Conversations[1].Lines.Any(l => l is { Kind: LineKind.Action, Text: "winkt" }));
        await bob.CloseAsync(bob.Conversations[1]);
        await UiThread.Until(() => anna.Transfers[0].State == DccState.Done);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Interrupted_download_continues(bool active) => WithFolder(async folder =>
    {
        var target = Path.Combine(folder, "in");
        var (anna, bob) = await Pair(target, active ? FreePort() : 0);
        var data = new byte[1_500_000];
        Random.Shared.NextBytes(data);
        var source = Path.Combine(folder, "mein foto.png");
        await File.WriteAllBytesAsync(source, data);

        // Ein Absender, der nach 500.000 Bytes auflegt.
        using var broken = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        broken.Start();
        await bob.HandleAsync(IrcMessage.Parse($":anna!u@h PRIVMSG bob :\u0001DCC SEND \"mein foto.png\" 2130706433 {((IPEndPoint)broken.LocalEndpoint).Port} {data.Length}\u0001")!);
        var run = bob.Transfers[0].AcceptAsync();
        using (var client = await broken.AcceptTcpClientAsync())
        {
            await client.GetStream().WriteAsync(data.AsMemory(0, 500_000));
            // Erst auflegen, wenn bob alle Bytes bestätigt hat. Die Dateigröße taugt dafür nicht,
            // weil ein kleiner letzter Rest bis zum Schließen im Schreibpuffer bleibt.
            var acknowledgement = new byte[4];
            do await client.GetStream().ReadExactlyAsync(acknowledgement).AsTask().WaitAsync(TimeSpan.FromSeconds(20));
            while (BinaryPrimitives.ReadUInt32BigEndian(acknowledgement) < 500_000);
        }
        await run;
        Assert.Equal(DccState.Failed, bob.Transfers[0].State);
        Assert.Contains("weiter", bob.Transfers[0].Status);

        await anna.ExecuteAsync(anna.Status, $"/dcc send bob {source}");
        await UiThread.Until(() => bob.Transfers.Count == 2);
        await bob.Transfers[1].AcceptAsync();
        await UiThread.Until(() => anna.Transfers[0].State is DccState.Done or DccState.Failed);

        Assert.Equal((DccState.Done, DccState.Done), (bob.Transfers[1].State, anna.Transfers[0].State));
        Assert.Equal((500_000L, 500_000L), (bob.Transfers[1].StartAt, anna.Transfers[0].StartAt));
        Assert.Equal(data, await File.ReadAllBytesAsync(Assert.Single(Directory.GetFiles(target))));
    });

    [Fact]
    public void Download_restarts_when_the_sender_cannot_resume() => WithFolder(async folder =>
    {
        var (_, bob) = await Pair(folder, 0, resumeWait: 0.2);
        async Task Offer(byte[] content, int size)
        {
            using var sender = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            sender.Start();
            await bob.HandleAsync(IrcMessage.Parse($":eva!e@h PRIVMSG bob :\u0001DCC SEND x.bin 2130706433 {((IPEndPoint)sender.LocalEndpoint).Port} {size}\u0001")!);
            var run = bob.Transfers[^1].AcceptAsync();
            using (var client = await sender.AcceptTcpClientAsync())
            {
                await client.GetStream().WriteAsync(content);
                client.Client.Shutdown(System.Net.Sockets.SocketShutdown.Send);
                await run;
            }
        }
        await Offer([1, 2, 3], 5);
        Assert.Single(Directory.GetFiles(folder));
        await Offer([5, 6, 7, 8, 9], 5);
        Assert.Equal(DccState.Done, bob.Transfers[1].State);
        Assert.Equal([5, 6, 7, 8, 9], await File.ReadAllBytesAsync(Assert.Single(Directory.GetFiles(folder))));
    });

    [Fact]
    public void Late_answer_to_resume_fails_cleanly() => WithFolder(async folder =>
    {
        var (_, bob) = await Pair(folder, 0, resumeWait: 0.2);
        using var sender = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        sender.Start();
        var port = ((IPEndPoint)sender.LocalEndpoint).Port;
        async Task<(Task Run, System.Net.Sockets.TcpClient Client)> Offer()
        {
            await bob.HandleAsync(IrcMessage.Parse($":eva!e@h PRIVMSG bob :\u0001DCC SEND x.bin 2130706433 {port} 5\u0001")!);
            return (bob.Transfers[^1].AcceptAsync(), await sender.AcceptTcpClientAsync());
        }
        var (run, client) = await Offer();
        await client.GetStream().WriteAsync(new byte[] { 1, 2, 3 });
        client.Client.Shutdown(System.Net.Sockets.SocketShutdown.Send);
        await run;
        client.Dispose();
        Assert.Single(Directory.GetFiles(folder));

        (run, client) = await Offer(); // Bis hier ist die Wartezeit abgelaufen, jetzt kommt die Zusage doch noch.
        using (client)
        {
            await client.GetStream().WriteAsync(new byte[] { 4, 5 });
            await bob.HandleAsync(IrcMessage.Parse($":eva!e@h PRIVMSG bob :\u0001DCC ACCEPT x.bin {port} 3\u0001")!);
            await run.WaitAsync(TimeSpan.FromSeconds(20));
        }
        Assert.Equal(DccState.Failed, bob.Transfers[1].State);
        Assert.Contains("zu spät", bob.Transfers[1].Status);
        Assert.Empty(Directory.GetFiles(folder));
    });

    [Theory]
    [InlineData("RESUME \"a b.txt\" 5000 100", false, 5000, 100L, "")]
    [InlineData("ACCEPT file.ext 0 100 77", true, 0, 100L, "77")]
    public void Resume_requests_are_parsed(string argument, bool isAccept, int port, long position, string token) =>
        Assert.Equal(new DccResume(isAccept, port, position, token), DccResume.Parse(argument));

    [Theory]
    [InlineData("RESUME x 5000")]
    [InlineData("RESUME x 5000 -1")]
    [InlineData("SEND x 134744072 5000 10")]
    public void Bad_resume_requests_are_rejected(string argument) => Assert.Null(DccResume.Parse(argument));

    [Fact]
    public void Cancelled_download_leaves_no_file() => WithFolder(async folder =>
    {
        var (_, bob) = await Pair(folder, 0);
        using var silent = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        await bob.HandleAsync(IrcMessage.Parse($":eva!e@h PRIVMSG bob :\u0001DCC SEND x.bin 2130706433 {((IPEndPoint)silent.LocalEndpoint).Port} 100\u0001")!);
        var transfer = bob.Transfers.Single();
        var run = transfer.AcceptAsync();
        await UiThread.Until(() => transfer.State == DccState.Running);
        transfer.Cancel();
        await run;
        Assert.Equal(DccState.Cancelled, transfer.State);
        Assert.Empty(Directory.GetFiles(folder));
    });

    [Theory]
    [InlineData("SEND ../../x.exe 134744072 5000 10", "x.exe")]
    [InlineData("SEND \"C:\\Windows\\a b.txt\" 134744072 5000 10", "a b.txt")]
    [InlineData("SEND .. 134744072 5000 10", "_")]
    [InlineData("SEND con.txt 134744072 5000 10", "_con.txt")]
    public void File_names_are_made_safe(string argument, string expected)
    {
        var offer = DccOffer.Parse(argument)!;
        Assert.Equal(expected, offer.FileName);
        Assert.Equal(IPAddress.Parse("8.8.8.8"), offer.Address);
    }

    [Theory]
    [InlineData("SEND x 134744072 22 10")]
    [InlineData("SEND x 134744072 5000")]
    [InlineData("SEND x 134744072 0 10")]
    [InlineData("SEND x 134744072 5000 -1")]
    [InlineData("FOO")]
    [InlineData("SEND")]
    public void Bad_offers_are_rejected(string argument) => Assert.Null(DccOffer.Parse(argument));

    [Theory]
    [InlineData("127.0.0.1", false)]
    [InlineData("::ffff:127.0.0.1", false)]
    [InlineData("169.254.1.1", false)]
    [InlineData("8.8.8.8", true)]
    [InlineData("192.168.1.5", true)]
    public void Loopback_is_never_contacted(string address, bool expected) => Assert.Equal(expected, DccOffer.IsReachable(IPAddress.Parse(address)));
}

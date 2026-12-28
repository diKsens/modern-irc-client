using System.Net;
using System.Text;

namespace IrcClient.Core.Tests;

public class RelayTests
{
    private const string Module = ":*modernirc!modernirc@modern-irc-bouncer PRIVMSG anna :";

    /// <summary>Liest vorgegebene Bytes und merkt sich, was der Client schreibt.</summary>
    private sealed class FakeStream(byte[] incoming) : Stream
    {
        private readonly MemoryStream _incoming = new(incoming);
        public MemoryStream Written { get; } = new();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => _incoming.Read(buffer, offset, count);
        public override void Write(byte[] buffer, int offset, int count) => Written.Write(buffer, offset, count);
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    private static async Task<(IrcSession Session, List<string> Sent)> Attached(FakeStream relay, string folder, string account = "anna/test")
    {
        var sent = new List<string>();
        var session = new IrcSession(new("irc.test", 6697, true, "anna") { Account = account })
        {
            Outgoing = line => { sent.Add(line); return Task.CompletedTask; },
            RelayStream = _ => Task.FromResult<Stream>(relay),
            Dcc = new(folder),
        };
        await session.RegisterAsync();
        await Receive(session, ":modern-irc-bouncer CAP x ACK :server-time", ":s 001 anna :Hi", Module + "RELAY ON");
        return (session, sent);
    }

    private static async Task Receive(IrcSession session, params string[] lines)
    {
        foreach (var line in lines) await session.HandleAsync(IrcMessage.Parse(line)!);
    }

    private static async Task Finished(DccTransfer transfer)
    {
        for (var i = 0; i < 500 && transfer.State is DccState.Waiting or DccState.Running; i++) await Task.Delay(10);
    }

    [Fact]
    public void Receives_a_file_over_the_relay() => UiThread.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        var relay = new FakeStream(Encoding.ASCII.GetBytes("OK 0\r\nhallo"));
        var (session, sent) = await Attached(relay, folder);
        Assert.Contains("PRIVMSG *modernirc :HELLO 2", sent);

        await Receive(session, Module + "RELAY OFFER 4 bert!b@example.org SEND 5 ein gruss.txt");
        var transfer = Assert.Single(session.Transfers);
        Assert.Equal(("bert", "ein gruss.txt", 5L), (transfer.Nick, transfer.FileName, transfer.Size));
        var accept = transfer.AcceptAsync();
        await Receive(session, Module + "RELAY GO A 4 SCHLUESSEL");
        await accept;

        Assert.Contains("PRIVMSG *modernirc :RELAY ACCEPT 4 0", sent);
        Assert.Equal(DccState.Done, transfer.State);
        Assert.Equal("hallo", File.ReadAllText(transfer.Path));
        Assert.StartsWith("RELAY SCHLUESSEL\r\n", Encoding.ASCII.GetString(relay.Written.ToArray()));
        Directory.Delete(folder, true);
    });

    [Fact]
    public void A_stranger_on_the_bouncer_port_gets_nothing() => UiThread.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        var file = Path.Combine(folder, "geheim.txt");
        File.WriteAllText(file, "geheim");
        var relay = new FakeStream(Encoding.ASCII.GetBytes("OK 0 198.51.100.7\r\n"));
        var (session, sent) = await Attached(relay, folder);
        IPAddress? asked = null;
        session.ConfirmDccPeer = (_, address, _) => { asked = address; return Task.FromResult(false); };

        await session.SendFileAsync("bert", file);
        await Receive(session, Module + "RELAY GO S 1 SCHLUESSEL");
        var transfer = Assert.Single(session.Transfers);
        await Finished(transfer);

        Assert.Contains("PRIVMSG *modernirc :RELAY SEND 1 bert 6 geheim.txt", sent);
        Assert.Equal(IPAddress.Parse("198.51.100.7"), asked);
        Assert.Equal(DccState.Failed, transfer.State);
        Assert.Equal("RELAY SCHLUESSEL\r\n", Encoding.ASCII.GetString(relay.Written.ToArray()));
        Directory.Delete(folder, true);
    });

    [Fact]
    public void Previews_can_be_tunnelled_through_the_bouncer() => UiThread.Run(async () =>
    {
        var relay = new FakeStream(Encoding.ASCII.GetBytes("OK 0\r\nantwort"));
        var (session, sent) = await Attached(relay, Path.GetTempPath());
        await Receive(session, Module + "TUNNEL ON");
        Assert.True(session.OffersTunnel);
        var opening = session.OpenTunnelAsync("example.org", 443, default);
        while (!sent.Contains("PRIVMSG *modernirc :RELAY TUNNEL 1 example.org 443")) await Task.Delay(10);
        await Receive(session, Module + "RELAY GO T 1 SCHLUESSEL");
        var buffer = new byte[7];
        await (await opening).ReadExactlyAsync(buffer);
        Assert.Equal("antwort", Encoding.ASCII.GetString(buffer));
    });

    [Fact]
    public void A_server_that_only_claims_to_be_a_bouncer_gets_no_settings_and_previews() => UiThread.Run(async () =>
    {
        var (session, _) = await Attached(new FakeStream([]), Path.GetTempPath(), account: "anna");
        await Receive(session, Module + "TUNNEL ON", Module + "SYNC ON", Module + "RELAY OFFER 4 bert!b@example.org SEND 5 gruss.txt");
        Assert.False(session.OffersTunnel);
        Assert.False(session.OffersSync);
        Assert.Empty(session.Transfers);
    });

    [Fact]
    public void A_refusal_ends_the_transfer_with_the_reason() => UiThread.Run(async () =>
    {
        var (session, _) = await Attached(new FakeStream([]), Path.GetTempPath());
        await session.OfferChatAsync("bert");
        await Receive(session, Module + "RELAY FAIL S 1 Kein Port frei.");
        var transfer = Assert.Single(session.Transfers);
        await Finished(transfer);
        Assert.Equal((DccState.Failed, "Kein Port frei."), (transfer.State, transfer.Status));
    });
}

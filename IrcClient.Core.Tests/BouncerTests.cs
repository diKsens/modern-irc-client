namespace IrcClient.Core.Tests;

public class BouncerTests
{
    private const string Now = "@time=2026-12-24T09:00:00.000Z ";
    private const string Earlier = "@time=2026-12-24T07:30:00.000Z ";

    private static (IrcSession Session, List<string> Sent) Make()
    {
        var sent = new List<string>();
        var session = new IrcSession(new("irc.test", 6697, true, "anna")) { Outgoing = line => { sent.Add(line); return Task.CompletedTask; } };
        return (session, sent);
    }

    private static async Task Receive(IrcSession session, params string[] lines)
    {
        foreach (var line in lines) await session.HandleAsync(IrcMessage.Parse(line)!);
    }

    private static async Task<(IrcSession, List<string>)> Attached()
    {
        var (session, sent) = Make();
        await session.RegisterAsync();
        await Receive(session, Now + ":znc CAP x ACK :server-time", Earlier + ":s 001 anna :Hi", Now + ":anna!a@h JOIN #a");
        sent.Clear();
        return (session, sent);
    }

    [Fact]
    public void Own_messages_to_services_stay_hidden_when_they_come_back() => UiThread.Run(async () =>
    {
        var (session, _) = await Attached();
        var lines = new List<string>();
        session.LineAdded += (_, line) => lines.Add(line.Text);
        await Receive(session, Earlier + ":anna!a@h PRIVMSG NickServ :IDENTIFY geheim",
            Now + ":anna!a@h PRIVMSG NickServ :IDENTIFY anna geheim",
            Now + ":altername!a@h PRIVMSG NickServ :GHOST anna geheim",
            Now + ":anna!a@h NOTICE NickServ :IDENTIFY geheim");
        Assert.Equal(["IDENTIFY …", "IDENTIFY …", "GHOST …", "IDENTIFY …"], lines);
    });

    [Fact]
    public void Time_is_read_from_tags()
    {
        var message = IrcMessage.Parse("@aaa=1;time=2026-12-24T07:30:00.123Z;x :bert!b@h PRIVMSG #a :@time=no")!;
        Assert.Equal(new DateTimeOffset(2026, 12, 24, 7, 30, 0, 123, TimeSpan.Zero), message.Time);
        Assert.Equal(("bert", "PRIVMSG", "@time=no"), (message.Nick, message.Command, message.Last));
        Assert.Null(IrcMessage.Parse("@time=gestern PING x")!.Time);
    }

    [Fact]
    public void Asks_for_server_time_and_ends_negotiation() => UiThread.Run(async () =>
    {
        foreach (var answer in new[] { "ACK", "NAK" })
        {
            var (session, sent) = Make();
            await session.RegisterAsync();
            Assert.Equal("CAP LS 302", sent[0]);
            await Receive(session, ":s CAP * LS :server-time");
            Assert.Equal("CAP REQ :server-time", sent[^1]);
            await Receive(session, $":s CAP * {answer} :server-time");
            Assert.Equal("CAP END", sent[^1]);
        }
    });

    [Fact]
    public void Server_without_cap_shows_no_error() => UiThread.Run(async () =>
    {
        var (session, _) = Make();
        await session.RegisterAsync();
        await Receive(session, ":s 421 * CAP :Unknown command", ":s 001 anna :Hi");
        Assert.DoesNotContain(session.Status.Lines, l => l.Text.Contains("CAP"));
    });

    [Fact]
    public void Replayed_messages_keep_their_time_and_trigger_nothing() => UiThread.Run(async () =>
    {
        var (session, sent) = await Attached();
        var events = 0;
        session.ScriptEventRaised += (_, _, _, _) => events++;
        await Receive(session,
            Earlier + ":bert!b@h PRIVMSG #a :anna: hallo",
            Earlier + ":bert!b@h PRIVMSG anna :\u0001VERSION\u0001",
            Earlier + ":bert!b@h PRIVMSG anna :\u0001DCC SEND x.txt 2130706433 5000 10\u0001");
        var channel = session.Conversations.Single(c => c.Name == "#a");
        var line = channel.Lines[^1];
        Assert.True(line.IsReplayed && line.IsMention);
        Assert.Equal(new DateTime(2026, 12, 24, 7, 30, 0, DateTimeKind.Utc).ToLocalTime(), line.Time);
        Assert.Equal(0, events);
        Assert.DoesNotContain(sent, l => l.Contains("VERSION"));
        Assert.Empty(session.Transfers);
    });

    [Fact]
    public void Live_messages_work_as_before() => UiThread.Run(async () =>
    {
        var (session, sent) = await Attached();
        await Receive(session, Now + ":bert!b@h PRIVMSG anna :\u0001VERSION\u0001", Now + ":bert!b@h PRIVMSG #a :hallo");
        Assert.Contains(sent, l => l.StartsWith("NOTICE bert :\u0001VERSION"));
        Assert.False(session.Conversations.Single(c => c.Name == "#a").Lines[^1].IsReplayed);
    });

    [Fact]
    public void Replaying_twice_shows_a_message_once() => UiThread.Run(async () =>
    {
        var (session, _) = await Attached();
        var message = Earlier + ":bert!b@h PRIVMSG #a :hallo";
        await Receive(session, message, message);
        Assert.Single(session.Conversations.Single(c => c.Name == "#a").Lines, l => l.Text == "hallo");
    });

    [Fact]
    public void Own_messages_from_another_device_are_own() => UiThread.Run(async () =>
    {
        var (session, _) = await Attached();
        await Receive(session, Earlier + ":anna!a@h PRIVMSG #a :von unterwegs, anna", Now + ":anna!a@h PRIVMSG bert :privat");
        var line = session.Conversations.Single(c => c.Name == "#a").Lines[^1];
        Assert.Equal((LineKind.OwnMessage, false), (line.Kind, line.IsMention));
        Assert.Equal("privat", session.Conversations.Single(c => c.Name == "bert").Lines[^1].Text);
        Assert.DoesNotContain(session.Conversations, c => c.Name == "anna");
    });

    [Fact]
    public void Missed_encrypted_messages_are_reported_once() => UiThread.Run(async () =>
    {
        var (session, sent) = await Attached();
        var message = Earlier + ":bert!b@h PRIVMSG anna :\u0001E2E DATA AAAA\u0001";
        await Receive(session, message, message);
        Assert.Single(session.Conversations.Single(c => c.Name == "bert").Lines);
        Assert.Empty(sent);
    });

    [Fact]
    public void Inbox_keeps_a_replayed_message_once() => UiThread.Run(async () =>
    {
        var (session, _) = await Attached();
        var inbox = new Inbox(new SavedLines(null, 10));
        session.LineAdded += (conversation, line) => inbox.Add(conversation, line, seen: false, keepEncrypted: false);
        var mention = Earlier + ":bert!b@h PRIVMSG #a :anna: hallo";
        var secret = Earlier + ":bert!b@h PRIVMSG anna :privat";
        await Receive(session, mention, secret);
        foreach (var conversation in session.Conversations) conversation.Clear(); // Wie nach einem Neustart.
        await Receive(session, mention, secret);
        Assert.Equal(2, inbox.Lines.Items.Count);
        Assert.Equal(2, inbox.Unread);
    });
}

namespace IrcClient.Core.Tests;

public class ReadStateTests
{
    private const string Now = "@time=2026-12-24T09:00:00.000Z ";
    private const string Module = ":*modernirc!modernirc@znc.in PRIVMSG anna :";

    private static async Task<(IrcSession Session, List<string> Sent)> Attached(string server = "irc.znc.in", bool hasModule = true)
    {
        var sent = new List<string>();
        var session = new IrcSession(new("irc.test", 6697, true, "anna")) { Outgoing = line => { sent.Add(line); return Task.CompletedTask; }, ReportPause = TimeSpan.FromMilliseconds(50) };
        await session.RegisterAsync();
        await Receive(session, Now + $":{server} CAP x ACK :server-time", ":s 001 anna :Hi", Now + ":anna!a@h JOIN #a");
        if (hasModule) await Receive(session, Module + "HELLO 1");
        return (session, sent);
    }

    private static async Task Receive(IrcSession session, params string[] lines)
    {
        foreach (var line in lines) await session.HandleAsync(IrcMessage.Parse(line)!);
    }

    private static string At(int hour, int minute) => $"@time=2026-12-24T{hour:00}:{minute:00}:00.000Z ";

    private static long Unix(int hour, int minute) => new DateTimeOffset(2026, 12, 24, hour, minute, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

    [Fact]
    public void Only_znc_is_greeted() => UiThread.Run(async () =>
    {
        var (_, sent) = await Attached(hasModule: false);
        Assert.Contains("PRIVMSG *modernirc :HELLO 1", sent);
        (_, sent) = await Attached("irc.libera.chat", hasModule: false);
        Assert.DoesNotContain(sent, l => l.Contains("modernirc"));
    });

    [Fact]
    public void Missing_module_stays_silent() => UiThread.Run(async () =>
    {
        var (session, sent) = await Attached(hasModule: false);
        await Receive(session, ":*status!status@znc.in PRIVMSG anna :No such module modernirc", Now + ":bert!b@h PRIVMSG #a :hallo");
        Assert.DoesNotContain(session.Conversations, c => c.Name == "*status");
        sent.Clear();
        session.ReportRead(session.Conversations.Single(c => c.Name == "#a"));
        Assert.Empty(sent);
    });

    [Fact]
    public void Reading_elsewhere_clears_older_messages_only() => UiThread.Run(async () =>
    {
        var (session, _) = await Attached();
        var elsewhere = new List<string>();
        session.ReadElsewhere += (window, _) => elsewhere.Add(window);
        session.ActiveConversation = session.Status;
        await Receive(session, At(7, 0) + ":bert!b@h PRIVMSG #a :anna: eins", At(8, 0) + ":bert!b@h PRIVMSG #a :zwei");
        var channel = session.Conversations.Single(c => c.Name == "#a");
        Assert.Equal((2, true), (channel.Unread, channel.HasMention));
        await Receive(session, Module + $"READ {Unix(7, 30)} #a");
        Assert.Equal((1, false), (channel.Unread, channel.HasMention));
        await Receive(session, Module + $"READ {Unix(8, 30)} #a");
        Assert.Equal(0, channel.Unread);
        Assert.Equal(["#a", "#a"], elsewhere);
        Assert.DoesNotContain(session.Conversations, c => c.Name.StartsWith('*'));
    });

    [Fact]
    public void Reading_here_is_reported_once_per_new_message() => UiThread.Run(async () =>
    {
        var (session, sent) = await Attached();
        await Receive(session, Now + ":bert!b@h PRIVMSG #a :hallo");
        var channel = session.Conversations.Single(c => c.Name == "#a");
        channel.MarkRead();
        sent.Clear();
        session.ReportRead(channel);
        session.ReportRead(channel);
        Assert.Equal(["PRIVMSG *modernirc :READ #a"], sent);
        await Receive(session, Now + ":bert!b@h PRIVMSG #a :noch was");
        channel.MarkRead();
        session.ReportRead(channel);
        await UiThread.Until(() => sent.Count == 2);
    });

    [Fact]
    public void Own_private_messages_are_sorted_in() => UiThread.Run(async () =>
    {
        var (session, sent) = await Attached();
        await Receive(session, At(7, 0) + ":bert!b@h PRIVMSG anna :frage", At(7, 10) + ":bert!b@h PRIVMSG anna :danke", At(7, 5) + ":anna!a@znc.in PRIVMSG bert :antwort");
        Assert.Equal(["frage", "antwort", "danke"], session.Conversations.Single(c => c.Name == "bert").Lines.Select(l => l.Text));
    });

    [Fact]
    public void Inbox_follows_the_other_device() => UiThread.Run(async () =>
    {
        var (session, _) = await Attached();
        var inbox = new Inbox(new SavedLines(null, 10));
        session.ActiveConversation = session.Status;
        session.LineAdded += (conversation, line) => inbox.Add(conversation, line, seen: false, keepEncrypted: false);
        session.ReadElsewhere += (window, until) => inbox.MarkRead(session, window, until);
        await Receive(session, At(7, 0) + ":bert!b@h PRIVMSG #a :anna: eins", At(8, 0) + ":bert!b@h PRIVMSG #a :anna: zwei");
        await Receive(session, Module + $"READ {Unix(7, 30)} #a");
        Assert.Equal(1, inbox.Unread);
    });
}

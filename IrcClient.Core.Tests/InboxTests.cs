namespace IrcClient.Core.Tests;

public class InboxTests
{
    private readonly IrcSession _session = new(new IrcSessionOptions("irc.test", 6697, true, "erik")) { Outgoing = _ => Task.CompletedTask };
    private readonly Inbox _inbox = new(new SavedLines(null, 300));
    private bool _seen;

    public InboxTests()
    {
        _session.LineAdded += (conversation, line) => _inbox.Add(conversation, line, _seen, false);
        _session.Renamed += _inbox.Rename;
    }

    private async Task Receive(params string[] lines)
    {
        foreach (var line in lines) await _session.HandleAsync(IrcMessage.Parse(line)!);
    }

    private Task Join() => Receive(":irc.test 001 erik :Willkommen", ":erik!d@host JOIN #c", ":irc.test 353 erik = #c :erik anna bob", ":irc.test 366 erik #c :Ende");

    private Conversation Chat(string name) => _session.Conversations.Single(c => c.Name == name);

    [Fact]
    public async Task Missed_topic_changes_show_up_live_ones_do_not()
    {
        await _session.RegisterAsync();
        await Join();
        await Receive(":anna!a@h TOPIC #c :live", "@time=2020-01-01T10:00:00.000Z :anna!a@h TOPIC #c :verpasst");
        Assert.Contains("verpasst", Assert.Single(_inbox.Lines.Items).Text);
    }

    [Fact]
    public async Task Mentions_stand_alone_and_private_chats_are_bundled()
    {
        await Join();
        await Receive(":anna!a@h PRIVMSG #c :nur so", ":anna!a@h PRIVMSG #c :erik: eins", ":bob!b@h PRIVMSG erik :hallo", ":anna!a@h PRIVMSG #c :erik: zwei", ":bob!b@h PRIVMSG erik :noch da?");
        Assert.Equal(3, _inbox.Lines.Items.Count);
        Assert.Equal(4, _inbox.Unread);
        var bob = Assert.Single(_inbox.Lines.Items, l => l.IsPrivate);
        Assert.Equal(("<bob> noch da?", 2), (bob.Text, bob.Unread));
        Assert.Equal(Chat("bob").Lines.First(l => l.Text == "hallo").Time, bob.First);
    }

    [Fact]
    public async Task Own_messages_and_notices_stay_out()
    {
        await Join();
        await Receive(":bob!b@h PRIVMSG erik :hallo");
        await _session.ExecuteAsync(Chat("bob"), "selber hallo");
        await _session.ExecuteAsync(Chat("bob"), "/me winkt");
        await Receive(":bob!b@h NOTICE erik :nur eine Notiz");
        Assert.Equal("<bob> hallo", Assert.Single(_inbox.Lines.Items).Text);
    }

    [Fact]
    public async Task Reading_clears_the_count_but_keeps_the_entry()
    {
        await Join();
        await Receive(":bob!b@h PRIVMSG erik :hallo", ":anna!a@h PRIVMSG #c :erik?");
        _inbox.MarkRead(Chat("bob"));
        Assert.Equal((2, 1), (_inbox.Lines.Items.Count, _inbox.Unread));
        Assert.Null(_inbox.Lines.Items.Single(l => l.IsPrivate).First);
        _inbox.MarkAllRead();
        Assert.Equal((2, 0), (_inbox.Lines.Items.Count, _inbox.Unread));

        _seen = true;
        await Receive(":bob!b@h PRIVMSG erik :gesehen");
        Assert.Equal(0, _inbox.Unread);
    }

    [Fact]
    public async Task A_new_nick_keeps_the_entry()
    {
        await Join();
        await Receive(":bob!b@h PRIVMSG erik :hallo", ":bob!b@h NICK robert", ":robert!b@h PRIVMSG erik :ich bins");
        var entry = Assert.Single(_inbox.Lines.Items);
        Assert.Equal(("robert", 2), (entry.Window, entry.Unread));
    }

    [Fact]
    public async Task Removing_works_after_the_entry_was_read()
    {
        await Join();
        await Receive(":bob!b@h PRIVMSG erik :hallo");
        var shown = _inbox.Lines.Items[0];
        _inbox.MarkRead(shown);
        _inbox.Lines.Remove(shown);
        Assert.Empty(_inbox.Lines.Items);
    }

    [Theory]
    [InlineData(false, "")]
    [InlineData(true, "<bob> geheim")]
    public async Task Encrypted_text_is_only_kept_when_allowed(bool keep, string text)
    {
        await Join();
        await Receive(":bob!b@h PRIVMSG erik :hallo");
        _inbox.Lines.Clear();
        _inbox.Add(Chat("bob"), new ChatLine(LineKind.Message, "bob", "geheim") { IsEncrypted = true }, false, keep);
        Assert.Equal(text, _inbox.Lines.Items[0].Text);
    }

    [Fact]
    public void Old_mention_files_still_load()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """[{"Network":"Libera","Window":"#c","Time":"2026-12-24T10:00:00","Text":"<anna> erik?"}]""");
            var line = Assert.Single(new SavedLines(path, 10).Items);
            Assert.Equal(("<anna> erik?", 0, false), (line.Text, line.Unread, line.IsPrivate));
        }
        finally { File.Delete(path); }
    }
}

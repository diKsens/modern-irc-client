namespace IrcClient.Core.Tests;

public class EmbeddedTests
{
    private readonly IrcSession _session = new(new IrcSessionOptions("irc.test", 6697, true, "erik")) { LookupWait = TimeSpan.FromMilliseconds(300) };
    private readonly List<string> _sent = [];

    public EmbeddedTests() => _session.Outgoing = line => { _sent.Add(line); return Task.CompletedTask; };

    private async Task Receive(params string[] lines)
    {
        foreach (var line in lines) await _session.HandleAsync(IrcMessage.Parse(line)!);
    }

    private async Task<Conversation> Joined()
    {
        await Receive(":irc.test 001 erik :Willkommen", ":erik!d@host JOIN #c", ":anna!a@h PRIVMSG #c :Guten \u0002Morgen\u0002 \"alle\"");
        return _session.Conversations.Single(c => c.Kind == ConversationKind.Channel);
    }

    private static ChatLine Message(string nick, string text) => new(LineKind.Message, nick, text);

    [Fact]
    public void Format_is_readable_and_round_trips()
    {
        var line = Message("anna", "Guten \u0002Morgen\u0002  \"alle\"");
        Assert.Equal("↩ anna \"Guten Morgen 'alle'\": Hallo: du", Embedded.FormatReply(line, "Hallo: du"));
        Assert.Equal(new ReplyInfo("anna", "Guten Morgen 'alle'", "Hallo: du"), Embedded.ParseReply(Embedded.FormatReply(line, "Hallo: du")));
    }

    [Fact]
    public void Quotes_are_short_and_not_nested()
    {
        var first = Message("anna", string.Concat(Enumerable.Repeat("👍🏽", 60)));
        Assert.Equal(string.Concat(Enumerable.Repeat("👍🏽", 30)) + "…", Embedded.Quote(first.Text));
        Assert.Equal("Ja", Embedded.Quote(Embedded.FormatReply(first, "Ja")));
    }

    [Fact]
    public async Task A_reply_is_sent_as_a_single_line()
    {
        var channel = await Joined();
        _sent.Clear();
        await _session.ExecuteAsync(channel, Embedded.FormatReply(channel.Lines[^1], "Hallo"));
        Assert.Equal(["PRIVMSG #c :↩ anna \"Guten Morgen 'alle'\": Hallo"], _sent);
    }

    [Fact]
    public async Task Replies_know_their_original_and_mention_only_its_author()
    {
        var channel = await Joined();
        await Receive(":bob!b@h PRIVMSG #c :↩ anna \"Guten Morgen 'alle'\": Hallo");
        var reply = channel.Lines[^1];
        Assert.Equal("Hallo", reply.Body);
        Assert.Same(channel.Lines[^2], channel.FindQuoted(reply.Reply!.Nick, reply.Reply.Quote, reply));

        await Receive(":bob!b@h PRIVMSG #c :↩ erik \"Test\": Ja", ":bob!b@h PRIVMSG #c :↩ anna \"erik ist da\": Ja");
        Assert.True(channel.Lines[^2].IsMention);
        Assert.False(channel.Lines[^1].IsMention);
    }

    [Fact]
    public async Task Can_be_switched_off()
    {
        var channel = await Joined();
        _session.ShowReplies = false;
        await Receive(":bob!b@h PRIVMSG #c :↩ anna \"Guten Morgen 'alle'\": Hallo");
        Assert.Equal(["↩ anna \"Guten Morgen 'alle'\": Hallo"], channel.Lines.TakeLast(1).Select(l => l.Body));
    }

    private const string Quoted = "anna \"Guten Morgen 'alle'\"";

    [Fact]
    public async Task Spectators_get_reactions_only_with_this_client()
    {
        var channel = await Joined();
        await Receive(":bob!b@h JOIN #c", ":anna!a@h JOIN #c", ":zoe!z@h JOIN #c", ":still!s@h JOIN #c", ":bob!b@h PRIVMSG #c :Hi", ":zoe!z@h PRIVMSG #c :Hey");
        var (line, count) = (channel.Lines.First(l => l.Nick == "anna"), channel.Lines.Count);
        _sent.Clear();

        // Gefragt wird nur, wer gerade mitredet, nicht anna und nicht die stille Person.
        var reacting = _session.ReactAsync(channel, line, "👍");
        Assert.Equal(["NOTICE anna :[#c] 👍 → \"Guten Morgen 'alle'\"", "PRIVMSG zoe :\x01VERSION\x01", "PRIVMSG bob :\x01VERSION\x01"], _sent);
        Assert.Equal(["erik"], Assert.Single(line.Reactions).Nicks);
        _sent.Clear();
        await Receive(":zoe!z@h NOTICE erik :\x01VERSION Modern IRC Client\x01", ":bob!b@h NOTICE erik :\x01VERSION mIRC v7.8\x01");
        await reacting;
        Assert.Equal([$"NOTICE zoe :\x01REACTION #c +👍 {Quoted}\x01"], _sent);
        Assert.Equal(count, channel.Lines.Count);

        // Zurücknehmen: Jetzt kommt es darauf an, was anna nutzt. Niemand wird ein zweites Mal gefragt.
        _sent.Clear();
        reacting = _session.ReactAsync(channel, line, "👍");
        await Receive(":anna!a@h NOTICE erik :\x01VERSION Modern IRC Client\x01");
        await reacting;
        Assert.Equal([$"NOTICE zoe :\x01REACTION #c -👍 {Quoted}\x01", "PRIVMSG anna :\x01VERSION\x01", $"NOTICE anna :\x01REACTION #c -👍 {Quoted}\x01"], _sent);
        Assert.Empty(line.Reactions);
    }

    [Fact]
    public async Task Classic_clients_are_asked_only_once()
    {
        var channel = await Joined();
        await Receive(":bob!b@h JOIN #c", ":bob!b@h PRIVMSG #c :Hallo");
        var line = channel.Lines[^1];
        _sent.Clear();
        await _session.ReactAsync(channel, line, "👍");
        Assert.Equal(["NOTICE bob :[#c] 👍 → \"Hallo\""], _sent);

        // An- und Abwählen schickt keine weiteren Textzeilen, und bob antwortet nicht auf die Frage nach dem Client.
        await _session.ReactAsync(channel, line, "👍");
        Assert.Equal("PRIVMSG bob :\x01VERSION\x01", _sent[^1]);
        await _session.ReactAsync(channel, line, "👍");
        await _session.ReactAsync(channel, line, "👍");
        await Receive(":bob!b@h QUIT :weg", ":bob!b@h JOIN #c");
        await _session.ReactAsync(channel, line, "👍");
        await _session.ReactAsync(channel, line, "👍");
        Assert.Equal(2, _sent.Count);
    }

    [Fact]
    public async Task Readable_reactions_appear_under_the_own_message()
    {
        var channel = await Joined();
        await Receive(":zoe!z@h JOIN #c");
        await _session.ExecuteAsync(channel, "Moin");
        var (line, count) = (channel.Lines[^1], channel.Lines.Count + _session.Status.Lines.Count);
        await Receive(":zoe!z@h NOTICE erik :[#c] 👍 → \"Moin\"");
        Assert.Equal(["zoe"], Assert.Single(line.Reactions).Nicks);
        Assert.Equal(count, channel.Lines.Count + _session.Status.Lines.Count);

        // zoe ist damit bekannt und bekommt Reaktionen ohne Nachfrage. Unpassender Text bleibt eine gewöhnliche Notice.
        _sent.Clear();
        await _session.ReactAsync(channel, line, "🎉");
        Assert.Equal(["NOTICE zoe :\x01REACTION #c +🎉 erik \"Moin\"\x01"], _sent);
        await Receive(":zoe!z@h NOTICE erik :[#c] 👍 → \"Gibt es nicht\"");
        Assert.Equal(count + 1, channel.Lines.Count + _session.Status.Lines.Count);
    }

    [Fact]
    public async Task A_version_asked_by_the_user_is_still_shown()
    {
        await Joined();
        var count = _session.Conversations.Sum(c => c.Lines.Count);
        await Receive(":bob!b@h NOTICE erik :\x01VERSION mIRC v7.8\x01");
        Assert.Equal(count + 1, _session.Conversations.Sum(c => c.Lines.Count));
    }

    [Fact]
    public async Task Incoming_reactions_are_shown_without_a_line()
    {
        var channel = await Joined();
        var line = channel.Lines[^1];
        await Receive($":zoe!z@h NOTICE erik :\x01REACTION #c +👍 {Quoted}\x01");
        Assert.Empty(line.Reactions); // zoe ist nicht im Channel.

        await Receive(":zoe!z@h JOIN #c");
        var count = channel.Lines.Count + _session.Status.Lines.Count;
        await Receive($":zoe!z@h NOTICE erik :\x01REACTION #c +👍 {Quoted}\x01", $":zoe!z@h NOTICE erik :\x01REACTION #c +👍 {Quoted}\x01",
            $":zoe!z@h NOTICE erik :\x01REACTION #c +abc {Quoted}\x01", ":zoe!z@h NOTICE erik :\x01REACTION Unsinn\x01");
        Assert.Equal(("👍", "zoe"), (Assert.Single(line.Reactions).Emoji, Assert.Single(line.Reactions[0].Nicks)));
        await Receive($":zoe!z@h NOTICE erik :\x01REACTION #c -👍 {Quoted}\x01");
        Assert.Empty(line.Reactions);
        Assert.Equal(count, channel.Lines.Count + _session.Status.Lines.Count);
    }

    [Fact]
    public async Task Private_chats_work_too()
    {
        await Receive(":irc.test 001 erik :Willkommen", ":anna!a@h PRIVMSG erik :Hallo");
        var query = _session.Conversations[^1];
        await Receive(":anna!a@h NOTICE erik :\x01VERSION Modern IRC Client\x01");
        _sent.Clear();
        await _session.ReactAsync(query, query.Lines[^1], "❤️");
        Assert.Equal(["NOTICE anna :\x01REACTION * +❤️ anna \"Hallo\"\x01"], _sent);
        await Receive(":anna!a@h NOTICE erik :\x01REACTION * +👍 anna \"Hallo\"\x01");
        Assert.Equal(["❤️", "👍"], query.Lines[^1].Reactions.Select(r => r.Emoji));
    }

    [Fact]
    public async Task Nothing_is_sent_when_the_author_is_gone()
    {
        var channel = await Joined(); // anna steht nicht in der Nutzerliste.
        var line = channel.Lines[^1];
        _sent.Clear();
        await _session.ReactAsync(channel, line, "👍");
        Assert.Empty(_sent);
        Assert.Empty(line.Reactions);
        Assert.Contains("nicht mehr da", channel.Lines[^1].Text);
    }
}

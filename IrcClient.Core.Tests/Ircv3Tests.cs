namespace IrcClient.Core.Tests;

public class Ircv3Tests
{
    private static (IrcSession Session, List<string> Sent) Make(bool useTls = true, StsPolicies? sts = null)
    {
        var sent = new List<string>();
        var session = new IrcSession(new("irc.test", useTls ? 6697 : 6667, useTls, "anna"))
        {
            Outgoing = line => { sent.Add(line); return Task.CompletedTask; },
        };
        if (sts is not null) session.StrictTransport = sts;
        return (session, sent);
    }

    private static async Task Receive(IrcSession session, params string[] lines)
    {
        foreach (var line in lines) await session.HandleAsync(IrcMessage.Parse(line)!);
    }

    /// <summary>Verbunden, mit allen genannten Erweiterungen, in #a zusammen mit bert.</summary>
    private static async Task<(IrcSession Session, List<string> Sent, Conversation Channel)> Join(string capabilities, params string[] isupport)
    {
        var (session, sent) = Make();
        await session.RegisterAsync();
        await Receive(session, $":s CAP * LS :{capabilities}", $":s CAP * ACK :{capabilities}", ":s 001 anna :Hi");
        if (isupport.Length > 0) await Receive(session, $":s 005 anna {string.Join(' ', isupport)} :are supported");
        await Receive(session, ":anna!a@h JOIN #a", ":s 353 anna = #a :anna @bert!b@host", ":s 366 anna #a :End");
        sent.Clear();
        return (session, sent, session.Conversations.Single(c => c.Name == "#a"));
    }

    private static ChatLine Last(Conversation channel) => channel.Lines[^1];

    [Fact]
    public void Tags_are_unescaped()
    {
        var m = IrcMessage.Parse(@"@msgid=a1;+x=eins\szwei\:\\;leer :b!c@d PRIVMSG #a :Hallo")!;
        Assert.Equal(("a1", "eins zwei;\\", ""), (m.Tag("msgid"), m.Tag("+x"), m.Tag("leer")));
        Assert.Null(m.Tag("fehlt"));
        Assert.Equal(@"a\sb\:c\\", IrcMessage.EscapeTag(@"a b;c\"));
    }

    [Fact]
    public void Requests_only_offered_capabilities_across_several_lines() => UiThread.Run(async () =>
    {
        var (session, sent) = Make();
        await session.RegisterAsync();
        sent.Clear();
        await Receive(session, ":s CAP * LS * :multi-prefix foo/bar");
        Assert.Empty(sent);
        await Receive(session, ":s CAP * LS :away-notify sts=duration=60");
        Assert.Equal(["CAP REQ :away-notify multi-prefix"], sent.Select(Sorted));
        await Receive(session, ":s CAP * ACK :away-notify multi-prefix");
        Assert.Equal("CAP END", sent[^1]);

        sent.Clear();
        await Receive(session, ":s 001 anna :Hi", ":s CAP anna NEW :setname foo/baz");
        Assert.Contains("CAP REQ :setname", sent);
        await Receive(session, ":s CAP anna ACK :setname", ":s CAP anna DEL :away-notify");
        Assert.Equal(["multi-prefix", "setname"], session.Capabilities.Order());
        Assert.DoesNotContain("CAP END", sent);

        static string Sorted(string line) => "CAP REQ :" + string.Join(' ', line[9..].Split(' ').Order());
    });

    [Fact]
    public void Nothing_offered_ends_negotiation() => UiThread.Run(async () =>
    {
        var (session, sent) = Make();
        await session.RegisterAsync();
        await Receive(session, ":s CAP * LS :");
        Assert.Equal("CAP END", sent[^1]);
    });

    [Fact]
    public void Strict_transport_upgrades_a_plain_connection() => UiThread.Run(async () =>
    {
        var sts = new StsPolicies();
        var (session, sent) = Make(useTls: false, sts: sts);
        await session.RegisterAsync();
        await Assert.ThrowsAnyAsync<IOException>(() => Receive(session, ":s CAP * LS :sts=port=6697"));
        Assert.Null(sts.Find("irc.test")); // Unverschlüsselt Gesagtes wird nicht gemerkt.

        var (secure, _) = Make(sts: sts);
        await secure.RegisterAsync();
        await Receive(secure, ":s CAP * LS :sts=duration=3600,port=6697");
        Assert.Equal(6697, sts.Find("IRC.test")!.Port);
        sts.Remember("irc.test", 6697, 0);
        Assert.Null(sts.Find("irc.test"));
    });

    [Fact]
    public void Echo_is_not_shown_twice_and_brings_the_message_id() => UiThread.Run(async () =>
    {
        foreach (var capabilities in new[] { "message-tags echo-message", "message-tags echo-message labeled-response batch" })
        {
            var (session, sent, channel) = await Join(capabilities);
            await session.ExecuteAsync(channel, "Hallo");
            var lines = channel.Lines.Count;
            var label = sent[^1].StartsWith("@label=") ? sent[^1].Split(' ')[0] + ";" : "@";
            await Receive(session, $"{label}msgid=m1 :anna!a@h PRIVMSG #a :Hallo");
            Assert.Equal(lines, channel.Lines.Count);
            Assert.Equal("m1", Last(channel).MessageId);
            // Vom anderen Gerät am selben Bouncer.
            await Receive(session, "@msgid=m2 :anna!a@h PRIVMSG #a :Von unterwegs");
            Assert.Equal((LineKind.OwnMessage, "Von unterwegs"), (Last(channel).Kind, Last(channel).Text));
        }
    });

    [Fact]
    public void Replies_carry_the_tag_and_are_recognised() => UiThread.Run(async () =>
    {
        var (session, sent, channel) = await Join("message-tags");
        await Receive(session, "@msgid=m1 :bert!b@h PRIVMSG #a :Wer kommt mit?");
        var question = Last(channel);
        await session.ExecuteAsync(channel, Embedded.FormatReply(question, "Ich"));
        Assert.Equal("@+reply=m1 PRIVMSG #a :↩ bert \"Wer kommt mit?\": Ich", sent[^1]);

        await Receive(session, "@msgid=m2;+reply=m1 :bert!b@h PRIVMSG #a :Niemand?");
        Assert.Equal(("bert", "Wer kommt mit?", "Niemand?"), (Last(channel).Reply!.Nick, Last(channel).Reply!.Quote, Last(channel).Body));
    });

    [Fact]
    public void Reactions_by_tag_appear_under_the_message() => UiThread.Run(async () =>
    {
        var (session, _, channel) = await Join("message-tags");
        await Receive(session, "@msgid=m1 :bert!b@h PRIVMSG #a :Hallo");
        var line = Last(channel);
        await Receive(session, "@+draft/react=👍;+reply=m1 :bert!b@h TAGMSG #a", "@+draft/react=👍;+reply=m1 :fremd!f@h TAGMSG #a");
        Assert.Equal(["bert"], Assert.Single(line.Reactions).Nicks);
        await Receive(session, "@+draft/unreact=👍;+reply=m1 :bert!b@h TAGMSG #a");
        Assert.Empty(line.Reactions);
    });

    [Fact]
    public void Own_reactions_go_as_tags_and_reach_classic_recipients_as_notice() => UiThread.Run(async () =>
    {
        var (session, sent, channel) = await Join("message-tags");
        await Receive(session, "@msgid=m1 :bert!b@h PRIVMSG #a :Hallo");
        var line = Last(channel);
        await session.ReactAsync(channel, line, "👍");
        Assert.Equal(["@+reply=m1;+draft/react=👍 TAGMSG #a", "NOTICE bert :[#a] 👍 → \"Hallo\""], sent);
        sent.Clear();
        await session.ReactAsync(channel, line, "👍");
        Assert.Equal(["@+reply=m1;+draft/unreact=👍 TAGMSG #a"], sent);

        // Wer selbst Tags schickt, braucht keine NOTICE.
        await Receive(session, "@+typing=active :bert!b@h TAGMSG #a");
        sent.Clear();
        await session.ReactAsync(channel, line, "🎉");
        Assert.Equal(["@+reply=m1;+draft/react=🎉 TAGMSG #a"], sent);
    });

    [Fact]
    public void Retracted_messages_are_replaced_and_can_be_revealed() => UiThread.Run(async () =>
    {
        var (session, sent, channel) = await Join("message-tags draft/message-redaction");
        await Receive(session, "@msgid=m1 :bert!b@h PRIVMSG #a :Mein Passwort ist x", ":bert!b@h PRIVMSG #a :danach");
        var line = channel.Lines[^2];
        Assert.False(session.CanRetract(channel, line)); // Fremd und kein Operator.
        await Receive(session, ":s MODE #a +o anna");
        await session.RetractAsync(channel, line);
        Assert.Equal("REDACT #a m1", sent[^1]);

        await Receive(session, ":bert!b@h REDACT #a m1 :Versehen");
        var gone = channel.Lines.Single(l => l.MessageId == "m1");
        Assert.DoesNotContain("Passwort", gone.Text);
        Assert.Contains("Versehen", gone.Text);
        Assert.False(Embedded.CanAnswer(gone));
        gone.ToggleDetails();
        Assert.Contains("Mein Passwort ist x", gone.Text);
    });

    private const string HistoryCaps = "message-tags server-time batch draft/chathistory draft/read-marker";

    [Fact]
    public void Missed_messages_are_fetched_sorted_and_read_state_applied() => UiThread.Run(async () =>
    {
        var (session, sent) = Make();
        await session.RegisterAsync();
        await Receive(session, $":s CAP * LS :{HistoryCaps}", $":s CAP * ACK :{HistoryCaps}", ":s 001 anna :Hi", ":s 005 anna CHATHISTORY=50 MSGREFTYPES=timestamp,msgid :ok");
        Assert.Contains(sent, l => l.StartsWith("CHATHISTORY TARGETS timestamp="));
        sent.Clear();
        await Receive(session, ":anna!a@h JOIN #a");
        Assert.Contains("CHATHISTORY LATEST #a * 50", sent);
        var channel = session.Conversations.Single(c => c.Name == "#a");
        var scripted = 0;
        session.ScriptEventRaised += (_, _, _, _) => scripted++;
        await Receive(session, ":s MARKREAD #a timestamp=2026-01-01T10:00:00.000Z", ":s BATCH +h1 chathistory #a",
            "@batch=h1;msgid=m2;time=2026-01-01T11:00:00.000Z :bert!b@h PRIVMSG #a :zwei",
            "@batch=h1;msgid=m1;time=2026-01-01T09:00:00.000Z :bert!b@h PRIVMSG #a :eins",
            "@batch=h1;msgid=m1;time=2026-01-01T09:00:00.000Z :bert!b@h PRIVMSG #a :eins",
            ":s BATCH -h1");
        Assert.Equal(["eins", "zwei", "Du bist #a beigetreten"], channel.Lines.Select(l => l.Text));
        Assert.Equal((1, 0), (channel.Unread, scripted));

        sent.Clear();
        var loading = session.LoadOlderAsync(channel);
        Assert.Contains("CHATHISTORY BEFORE #a msgid=m1 50", sent);
        await Receive(session, "@draft/chathistory-end :s BATCH +h2 chathistory #a", "@batch=h2;msgid=m0;time=2025-12-31T09:00:00.000Z :bert!b@h PRIVMSG #a :null", ":s BATCH -h2");
        Assert.Equal(1, await loading);
        Assert.Equal("null", channel.Lines[0].Text);
        Assert.False(session.HasOlder(channel));
    });

    [Fact]
    public void Private_chats_with_missed_messages_are_found_and_reading_is_reported() => UiThread.Run(async () =>
    {
        var (session, sent) = Make();
        await session.RegisterAsync();
        await Receive(session, $":s CAP * LS :{HistoryCaps}", $":s CAP * ACK :{HistoryCaps}", ":s 001 anna :Hi", ":s 005 anna CHATHISTORY=200 :ok");
        sent.Clear();
        await Receive(session, ":s BATCH +t draft/chathistory-targets", "@batch=t :s CHATHISTORY TARGETS cleo 2026-01-01T09:00:00.000Z", ":s BATCH -t");
        Assert.Equal(["MARKREAD cleo", "CHATHISTORY LATEST cleo * 100"], sent);
        await Receive(session, ":s BATCH +h chathistory cleo", "@batch=h;msgid=c1;time=2026-01-01T09:00:00.000Z :cleo!c@h PRIVMSG anna :bist du da?", ":s BATCH -h");
        var query = session.Conversations.Single(c => c.Name == "cleo");
        sent.Clear();
        session.ReportRead(query);
        Assert.Equal(["MARKREAD cleo timestamp=2026-01-01T09:00:00.000Z"], sent);
    });

    [Fact]
    public void Typing_is_shown_until_the_message_arrives_and_sent_only_on_request() => UiThread.Run(async () =>
    {
        var (session, sent, channel) = await Join("message-tags");
        await Receive(session, "@+typing=active :bert!b@h TAGMSG #a");
        Assert.Equal(["bert"], channel.Typing);
        await Receive(session, ":bert!b@h PRIVMSG #a :fertig");
        Assert.Empty(channel.Typing);

        session.NotifyTyping(channel, "Ha");
        Assert.Empty(sent);
        session.SendTyping = true;
        session.NotifyTyping(channel, "/msg x geheim");
        session.NotifyTyping(channel, "Ha");
        session.NotifyTyping(channel, "Hal");
        session.NotifyTyping(channel, "");
        Assert.Equal(["@+typing=active TAGMSG #a", "@+typing=done TAGMSG #a"], sent);
    });

    [Fact]
    public void Away_accounts_and_hosts_follow_the_server() => UiThread.Run(async () =>
    {
        var (session, sent, channel) = await Join("away-notify account-notify extended-join userhost-in-names multi-prefix", "WHOX");
        ChannelUser User(string nick) => channel.Users.Single(u => u.Nick == nick);
        Assert.Equal("@", User("bert").Symbol);

        await Receive(session, ":bert!b@h AWAY :Mittag", ":bert!b@h ACCOUNT bertkonto");
        Assert.Equal((true, "bertkonto"), (User("bert").IsAway, User("bert").Account));
        await Receive(session, ":s MODE #a +v bert", ":bert!b@h NICK bertl", ":bertl!b@h AWAY");
        Assert.Equal((false, "bertkonto"), (User("bertl").IsAway, User("bertl").Account));

        await Receive(session, ":cleo!c@h JOIN #a cleokonto :Cleo");
        Assert.Equal("cleokonto", User("cleo").Account);

        // Ein frisch betretener Channel wird abgefragt, die Antwort erscheint nicht als Text.
        await Receive(session, ":anna!a@h JOIN #b");
        Assert.Contains("WHO #b %tcnfa,152", sent);
        var other = session.Conversations.Single(c => c.Name == "#b");
        await Receive(session, ":s 353 anna = #b :anna dora", ":s 366 anna #b :End");
        var lines = session.Status.Lines.Count + other.Lines.Count;
        await Receive(session, ":s 354 anna 152 #b dora G* 0", ":s 315 anna #b :End of WHO");
        Assert.True(other.Users.Single(u => u.Nick == "dora").IsAway);
        Assert.Equal(lines, session.Status.Lines.Count + other.Lines.Count);
    });

    [Fact]
    public void Invitations_for_others_and_standard_replies_are_readable() => UiThread.Run(async () =>
    {
        var (session, _, channel) = await Join("invite-notify standard-replies");
        await Receive(session, ":bert!b@h INVITE cleo #a");
        Assert.Contains("cleo", Last(channel).Text);
        await Receive(session, ":s FAIL JOIN BANNED #a :Du bist gebannt");
        Assert.Equal((LineKind.Error, "JOIN: Du bist gebannt"), (Last(channel).Kind, Last(channel).Text));
    });

    [Fact]
    public void Friends_are_watched_with_monitor() => UiThread.Run(async () =>
    {
        var (session, sent, _) = await Join("message-tags", "MONITOR=100");
        var seen = new List<(string, bool)>();
        session.FriendPresenceChanged += (nick, online) => seen.Add((nick, online));
        session.AddFriend("Cleo");
        Assert.Equal(["MONITOR + Cleo"], sent);
        await Receive(session, ":s 730 anna :cleo!c@h", ":s 731 anna :cleo");
        Assert.Equal([("Cleo", true), ("Cleo", false)], seen);
        session.RemoveFriend("cleo");
        Assert.Equal("MONITOR - cleo", sent[^1]);
    });
}

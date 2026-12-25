namespace IrcClient.Core.Tests;

public class IrcSessionTests
{
    private readonly IrcSession _session = new(new IrcSessionOptions("irc.test", 6697, true, "erik") { Channels = ["#c"] });
    private readonly List<string> _sent = [];

    public IrcSessionTests()
    {
        _session.Outgoing = line => { _sent.Add(line); return Task.CompletedTask; };
        _session.ActivationRequested += c => _session.ActiveConversation = c;
    }

    private async Task Receive(params string[] lines)
    {
        foreach (var line in lines) await _session.HandleAsync(IrcMessage.Parse(line)!);
    }

    private async Task<Conversation> Joined()
    {
        await Receive(":irc.test 001 erik :Willkommen",
            ":irc.test 005 erik PREFIX=(qaohv)~&@%+ CHANMODES=eIbq,k,flj,CFLMPQST CHANTYPES=# NETWORK=TestNet :are supported",
            ":erik!d@host JOIN #c",
            ":irc.test 353 erik = #c :zoe @anna erik",
            ":irc.test 353 erik = #c :+bob ~chef @%Mia",
            ":irc.test 366 erik #c :Ende");
        return _session.Conversations.Single(c => c.Kind == ConversationKind.Channel);
    }

    private static string[] Names(Conversation c) => [.. c.Users.Select(u => u.DisplayName)];

    [Fact]
    public async Task Welcome_joins_configured_channels()
    {
        await Receive(":irc.test 001 erik :Willkommen");
        Assert.Contains("JOIN #c", _sent);
        Assert.Equal(SessionState.Connected, _session.State);
    }

    [Fact]
    public async Task Multiline_text_never_runs_commands()
    {
        var channel = await Joined();
        _sent.Clear();
        Assert.True(await _session.ExecuteAsync(channel, "Schau mal:\r/etc/hosts\r\n/quit"));
        Assert.Equal(["PRIVMSG #c :Schau mal:", "PRIVMSG #c :/etc/hosts", "PRIVMSG #c :/quit"], _sent);
    }

    [Fact]
    public async Task Names_are_sorted_by_rank_then_name()
    {
        var channel = await Joined();
        Assert.Equal(["~chef", "@anna", "@Mia", "+bob", "erik", "zoe"], Names(channel));
        Assert.Equal("TestNet", _session.Status.Name);
    }

    [Fact]
    public async Task User_list_follows_join_part_nick_mode_kick_quit()
    {
        var channel = await Joined();
        await Receive(":neu!n@h JOIN #c", ":chef!c@h MODE #c +ov-o erik zoe anna", ":Mia!m@h NICK :Ina", ":chef!c@h KICK #c bob :raus",
            ":neu!n@h QUIT :weg");
        Assert.Equal(["~chef", "@erik", "@Ina", "+zoe", "anna"], Names(channel));
        await Receive(":chef!c@h MODE #c -o Ina");
        Assert.Contains("%Ina", Names(channel)); // Der niedrigere Rang bleibt erhalten.
    }

    [Fact]
    public async Task List_modes_do_not_shift_parameters()
    {
        var channel = await Joined();
        await Receive(":chef!c@h MODE #c +blov *!*@x 50 zoe erik");
        Assert.Equal("ov", string.Concat(channel.Users.Where(u => u.Nick is "zoe" or "erik").OrderByDescending(u => u.Nick).Select(u => u.Modes)));
    }

    [Fact]
    public async Task Private_message_opens_query_and_counts_unread()
    {
        await Joined();
        await Receive(":bob!b@h PRIVMSG erik :Hallo");
        var query = _session.Conversations.Single(c => c.Kind == ConversationKind.Query);
        Assert.Equal(("bob", 1, true), (query.Name, query.Unread, query.HasMention));
        await Receive(":bob!b@h NICK robert");
        Assert.Equal("robert", query.Name);
    }

    [Fact]
    public async Task Channel_names_are_case_insensitive()
    {
        var channel = await Joined();
        await Receive(":bob!b@h PRIVMSG #C :Hi erik");
        Assert.Equal("Hi erik", channel.Lines[^1].Text);
        Assert.True(channel.Lines[^1].IsMention);
    }

    [Fact]
    public async Task Action_and_long_messages_respect_line_limit()
    {
        var channel = await Joined();
        _sent.Clear();
        Assert.True(await _session.ExecuteAsync(channel, "/me winkt"));
        Assert.Equal("PRIVMSG #c :\u0001ACTION winkt\u0001", _sent.Single());
        _sent.Clear();
        await _session.ExecuteAsync(channel, string.Join(' ', Enumerable.Repeat("wörter", 200)));
        Assert.True(_sent.Count > 2);
        Assert.All(_sent, IrcConnection.Validate);
    }

    [Theory]
    [InlineData("/op a b c d", "MODE #c +ooo a b c|MODE #c +o d")]
    [InlineData("/kick bob du nervst", "KICK #c bob :du nervst")]
    [InlineData("/ban bob", "MODE #c +b bob!*@*")]
    [InlineData("/topic Neues Thema", "TOPIC #c :Neues Thema")]
    [InlineData("/join test geheim", "JOIN #test geheim")]
    [InlineData("/mode +i", "MODE #c +i")]
    [InlineData("//kein befehl", "PRIVMSG #c :/kein befehl")]
    [InlineData("/slap bob", "PRIVMSG #c :\u0001ACTION slaps bob around a bit with a large trout\u0001")]
    [InlineData("/ns IDENTIFY geheim", "PRIVMSG NickServ :IDENTIFY geheim")]
    public async Task Commands_send_expected_lines(string input, string expected)
    {
        var channel = await Joined();
        _sent.Clear();
        Assert.True(await _session.ExecuteAsync(channel, input));
        Assert.Equal(expected.Split('|'), _sent);
        Assert.DoesNotContain(channel.Lines, l => l.Text.Contains("geheim"));
    }

    [Theory]
    [InlineData("/gibtsnicht")]
    [InlineData("/kick")]
    public async Task Wrong_commands_show_an_error(string input)
    {
        var channel = await Joined();
        _sent.Clear();
        Assert.False(await _session.ExecuteAsync(channel, input));
        Assert.Empty(_sent);
        Assert.Equal(LineKind.Error, channel.Lines[^1].Kind);
    }

    [Fact]
    public async Task Ctcp_version_is_answered_once_within_two_seconds()
    {
        await Joined();
        _sent.Clear();
        await Receive(":bob!b@h PRIVMSG erik :\u0001VERSION\u0001", ":bob!b@h PRIVMSG erik :\u0001VERSION\u0001");
        Assert.StartsWith("NOTICE bob :\u0001VERSION ", _sent.Single());
    }

    [Fact]
    public async Task Ignored_nick_is_silent()
    {
        var channel = await Joined();
        await _session.ExecuteAsync(channel, "/ignore BOB");
        var before = channel.Lines.Count;
        await Receive(":bob!b@h PRIVMSG #c :spam");
        Assert.Equal(before, channel.Lines.Count);
    }

    [Fact]
    public async Task Nick_in_use_gets_alternative()
    {
        await Receive(":irc.test 433 * erik :Nickname is already in use");
        Assert.Equal("NICK erik_", _sent.Single());
    }

    [Fact]
    public async Task Channel_list_is_collected()
    {
        var complete = false;
        _session.ChannelListChanged += done => complete = done;
        await Receive(":s 321 erik Channel :Users", ":s 322 erik #a 12 :\x02Thema", ":s 322 erik #b 3 :", ":s 323 erik :End");
        Assert.True(complete);
        Assert.Equal([new("#a", 12, "Thema"), new("#b", 3, "")], _session.ChannelList);
    }

    [Fact]
    public async Task Kick_of_self_keeps_window()
    {
        var channel = await Joined();
        await Receive(":chef!c@h KICK #c erik :tschüss");
        Assert.False(channel.IsJoined);
        Assert.Contains(channel, _session.Conversations);
        Assert.False(await _session.ExecuteAsync(channel, "hallo?"));
    }

    [Fact]
    public async Task Friends_are_tracked_with_ison()
    {
        var changes = new List<(string, bool)>();
        _session.FriendPresenceChanged += (nick, online) => changes.Add((nick, online));
        var channel = await Joined();
        _sent.Clear();
        await _session.ExecuteAsync(channel, "/notify Bob");
        Assert.Equal("ISON Bob", _sent.Single());
        await Receive(":irc.test 303 erik :bob ");
        Assert.Equal(["Bob"], _session.OnlineFriends);
        await _session.ExecuteAsync(channel, "/notify anna");
        await Receive(":irc.test 303 erik :anna");
        Assert.Equal([("Bob", true), ("Bob", false), ("anna", true)], changes);
    }

    [Fact]
    public async Task Join_and_part_lines_can_be_hidden()
    {
        var channel = await Joined();
        _session.JoinParts = JoinPartMode.Hide;
        var before = channel.Lines.Count;
        await Receive(":neu!n@h JOIN #c", ":neu!n@h PART #c", ":bob!b@h QUIT :weg");
        Assert.Equal(before, channel.Lines.Count);
        Assert.DoesNotContain(channel.Users, u => u.Nick is "neu" or "bob");
    }

    [Fact]
    public async Task Aliases_expand_and_can_wrap_builtin_commands()
    {
        _session.Script = Script.Parse("alias hi { me grüßt $1 | msg # Hallo $1 $+ ! $2- }\nalias kick kick $1 Regel: $2-");
        Assert.Empty(_session.Script.Errors);
        var channel = await Joined();
        _sent.Clear();
        await _session.ExecuteAsync(channel, "/hi bob wie gehts");
        await _session.ExecuteAsync(channel, "/kick bob Spam");
        Assert.Equal(["PRIVMSG #c :\u0001ACTION grüßt bob\u0001", "PRIVMSG #c :Hallo bob! wie gehts", "KICK #c bob :Regel: Spam"], _sent);
    }

    [Fact]
    public async Task Events_answer_but_never_execute_foreign_text()
    {
        _session.Script = Script.Parse("on *:TEXT:!echo*:#:{ msg $chan $nick sagt $2- }\non *:JOIN:#c:msg $chan Hallo $nick");
        Assert.Empty(_session.Script.Errors);
        await Joined();
        _sent.Clear();
        await Receive(":bob!b@h PRIVMSG #c :!echo a | quit $me /quit", ":bob!b@h PRIVMSG erik :!echo privat", ":neu!n@h JOIN #c");
        Assert.Equal(["PRIVMSG #c :bob sagt a | quit $me /quit", "PRIVMSG #c :Hallo neu"], _sent);
    }

    [Fact]
    public async Task Event_storms_are_limited()
    {
        _session.Script = Script.Parse("on *:TEXT:*:#:{ say ja }");
        await Joined();
        _sent.Clear();
        for (var i = 0; i < 20; i++) await Receive(":bob!b@h PRIVMSG #c :x");
        Assert.Equal(5, _sent.Count);
    }

    [Fact]
    public async Task Aliases_calling_each_other_stop()
    {
        _session.Script = Script.Parse("alias a { b }\nalias b { a }");
        var channel = await Joined();
        await _session.ExecuteAsync(channel, "/a");
        Assert.Equal(LineKind.Error, channel.Lines[^1].Kind);
    }

    [Fact]
    public async Task Messages_of_one_person_form_a_group()
    {
        var channel = await Joined();
        _session.ActiveConversation = channel;
        await Receive(":bob!b@h PRIVMSG #c :a", ":bob!b@h PRIVMSG #c :b", ":anna!a@h PRIVMSG #c :c", ":anna!a@h PRIVMSG #c :\u0001ACTION winkt\u0001", ":anna!a@h PRIVMSG #c :d");
        Assert.Equal([true, false, true, true, true], channel.Lines.TakeLast(5).Select(l => l.StartsGroup));
        Assert.DoesNotContain(channel.Lines, l => l.IsFirstUnread || l.StartsDay);
    }

    [Fact]
    public async Task First_unread_message_is_marked_until_the_window_is_left()
    {
        var channel = await Joined();
        _session.ActiveConversation = _session.Status;
        await Receive(":bob!b@h PRIVMSG #c :a", ":bob!b@h PRIVMSG #c :b");
        Assert.Equal("a", Assert.Single(channel.Lines, l => l.IsFirstUnread).Text);

        channel.MarkRead();
        Assert.Single(channel.Lines, l => l.IsFirstUnread);
        await Receive(":bob!b@h PRIVMSG #c :c");
        Assert.Equal("c", Assert.Single(channel.Lines, l => l.IsFirstUnread).Text);
        channel.ClearUnreadMarker();
        Assert.DoesNotContain(channel.Lines, l => l.IsFirstUnread);
    }
}

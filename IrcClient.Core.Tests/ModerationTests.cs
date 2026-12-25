namespace IrcClient.Core.Tests;

public class ModerationTests
{
    private readonly ChannelGuard _guard = new();
    private readonly IrcSession _session;
    private readonly List<string> _sent = [];

    public ModerationTests()
    {
        _session = new(new IrcSessionOptions("irc.test", 6697, true, "erik")) { GuardMinute = TimeSpan.FromMilliseconds(20), BanListWait = TimeSpan.FromSeconds(2), FindGuard = _ => _guard };
        _session.Outgoing = line => { _sent.Add(line); return Task.CompletedTask; };
    }

    private async Task Receive(params string[] lines)
    {
        foreach (var line in lines) await _session.HandleAsync(IrcMessage.Parse(line)!);
    }

    private async Task<Conversation> Joined(string me = "@erik")
    {
        await Receive(":irc.test 001 erik :Willkommen", ":erik!d@host JOIN #c", $":irc.test 353 erik = #c :{me} anna +vera", ":irc.test 366 erik #c :Ende", ":irc.test 324 erik #c +nt");
        _sent.Clear();
        return _session.Conversations.Single(c => c.Kind == ConversationKind.Channel);
    }

    private Task Flood(string nick, int count) => Receive([.. Enumerable.Range(0, count).Select(i => $":{nick}!u@{nick}.host PRIVMSG #c :{i}")]);

    [Fact]
    public async Task Ban_list_is_loaded_without_filling_the_chat()
    {
        var channel = await Joined();
        var lines = channel.Lines.Count;
        var bans = _session.LoadBansAsync(channel);
        await Receive(":irc.test 367 erik #c *!*@a.host anna!a@h 1766500000", ":irc.test 367 erik #c bob!*@*", ":irc.test 368 erik #c :Ende");
        Assert.Equal([("*!*@a.host", "anna", true), ("bob!*@*", "", false)], (await bans).Select(b => (b.Mask, b.By, b.Since is not null)));
        Assert.Equal(["MODE #c b"], _sent);
        Assert.Equal(lines, channel.Lines.Count);

        await Receive(":irc.test 367 erik #c bob!*@*"); // Von /bans, soll sichtbar sein.
        Assert.Equal(lines + 1, channel.Lines.Count);
    }

    [Fact]
    public async Task Ban_list_reports_errors()
    {
        var channel = await Joined();
        var refused = _session.LoadBansAsync(channel);
        await Receive(":irc.test 482 erik #c :You're not channel operator");
        Assert.Contains("operator", (await Assert.ThrowsAsync<IOException>(() => refused)).Message);
        await Assert.ThrowsAsync<IOException>(() => _session.LoadBansAsync(channel)); // Keine Antwort.
    }

    [Fact]
    public async Task Topic_needs_a_rank_only_with_mode_t()
    {
        var channel = await Joined("erik");
        Assert.False(_session.CanSetTopic(channel));
        await Receive(":anna!a@h MODE #c -t", ":irc.test 324 erik #c +n");
        Assert.True(_session.CanSetTopic(channel));
        await Receive(":anna!a@h MODE #c +t", ":anna!a@h MODE #c +o erik", ":irc.test 324 erik #c +nt");
        Assert.True(_session.CanSetTopic(channel));

        _sent.Clear();
        await _session.SetTopicAsync(channel, "Neu\r\nzweite Zeile");
        await _session.SetTopicAsync(channel, "");
        Assert.Equal(["TOPIC #c :Neu zweite Zeile", "TOPIC #c :"], _sent);
    }

    [Fact]
    public async Task Modes_are_changed_three_at_a_time()
    {
        var channel = await Joined();
        var before = ChannelModes.Parse("+ntkl geheim 50", _session.Features);
        Assert.Equal(("geheim", 50, 2), (before.Key, before.Limit, before.Flags.Count));
        await _session.ChangeModesAsync(channel, before.ChangesTo(new(new HashSet<char> { 'n', 'm', 'i' }, "neu", 0)));
        Assert.Equal(["MODE #c +m+i-t", "MODE #c -k+k-l geheim neu"], _sent);
        await Assert.ThrowsAsync<IOException>(() => _session.ChangeModesAsync(channel, [("+k", "a b")]));
        Assert.Empty(before.ChangesTo(before));
    }

    [Fact]
    public async Task Flooders_are_kicked_only_when_wanted_and_allowed()
    {
        await Joined();
        await Flood("anna", 20);
        Assert.Empty(_sent);

        _guard.StopsFlood = true;
        await Flood("anna", 5);
        await Flood("vera", 20); // Hat einen Rang.
        Assert.Empty(_sent);
        await Flood("anna", 1);
        Assert.Equal(["KICK #c anna :Flood"], _sent);
    }

    [Fact]
    public async Task Without_operator_status_the_guard_does_nothing()
    {
        await Joined("+erik");
        (_guard.StopsFlood, _guard.StopsJoinWaves) = (true, true);
        await Flood("anna", 20);
        await Receive([.. Enumerable.Range(0, 20).Select(i => $":g{i}!u@h JOIN #c")]);
        Assert.Empty(_sent);
    }

    [Fact]
    public async Task Flood_bans_are_lifted_again()
    {
        await Joined();
        (_guard.StopsFlood, _guard.BansFlooders, _guard.BanMinutes) = (true, true, 1);
        await Flood("anna", 6);
        Assert.Equal(["MODE #c +b *!*@anna.host", "KICK #c anna :Flood"], _sent);
        await Until(() => _sent.Contains("MODE #c -b *!*@anna.host"));
    }

    [Fact]
    public async Task Join_waves_lock_the_channel_for_a_while()
    {
        var channel = await Joined();
        (_guard.StopsJoinWaves, _guard.LockMinutes) = (true, 5);
        await Receive([.. Enumerable.Range(0, 20).Select(i => $":g{i}!u@h JOIN #c")]);
        Assert.Equal(["MODE #c +i"], _sent);
        Assert.Contains(channel.Lines, l => l.Text.StartsWith("Schutz: 8 Beitritte"));
        await Until(() => _sent.Contains("MODE #c -i"));
    }

    [Fact]
    public async Task Returning_from_a_netsplit_is_no_wave()
    {
        await Joined();
        _guard.StopsJoinWaves = true;
        var nicks = Enumerable.Range(0, 20).Select(i => $"g{i}").ToList();
        await Receive([.. nicks.Take(7).Select(n => $":{n}!u@h JOIN #c")]);
        await Receive([.. nicks.Select(n => $":{n}!u@h QUIT :*.net *.split"), .. nicks.Select(n => $":{n}!u@h JOIN #c")]);
        Assert.Empty(_sent);
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++) await Task.Delay(20);
        Assert.True(condition());
    }
}

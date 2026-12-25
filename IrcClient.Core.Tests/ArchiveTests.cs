namespace IrcClient.Core.Tests;

public class ArchiveTests
{
    private const string Now = "@time=2026-12-24T09:00:00.000Z ";
    private const string Module = ":*modernirc!modernirc@znc.in PRIVMSG anna :";

    private static async Task<(IrcSession Session, List<string> Sent)> Attached(int level = 3)
    {
        var sent = new List<string>();
        var session = new IrcSession(new("irc.test", 6697, true, "anna")) { Outgoing = line => { sent.Add(line); return Task.CompletedTask; }, ArchiveTimeout = TimeSpan.FromSeconds(2) };
        await session.RegisterAsync();
        await Receive(session, Now + ":irc.znc.in CAP x ACK :server-time", ":s 001 anna :Hi", Now + ":anna!a@h JOIN #a", Module + $"HELLO {level}");
        sent.Clear();
        return (session, sent);
    }

    private static async Task Receive(IrcSession session, params string[] lines)
    {
        foreach (var line in lines) await session.HandleAsync(IrcMessage.Parse(line)!);
    }

    private static long Unix(DateTime local) => new DateTimeOffset(local).ToUnixTimeMilliseconds();

    [Fact]
    public void Old_module_is_not_asked() => UiThread.Run(async () =>
    {
        var (session, sent) = await Attached(level: 1);
        Assert.False(session.HasArchive);
        Assert.Empty(await session.SearchArchiveAsync("hallo", 10, default));
        Assert.Empty(sent);
    });

    [Fact]
    public void Search_collects_hits_until_the_end() => UiThread.Run(async () =>
    {
        var (session, sent) = await Attached();
        var search = session.SearchArchiveAsync("  zwei   wörter ", 10, default);
        Assert.Equal(["PRIVMSG *modernirc :SEARCH 1 10 * zwei wörter"], sent);
        var time = DateTime.Today.AddDays(-30);
        // Die Uhr des Bouncers geht in diesem Test nach: die erste Zeile mit server-time liegt fest.
        await Receive(session, Module + $"HIT 1 7 {Unix(time)} #a bert msg zwei  wörter: ja", Module + $"HIT 1 3 {Unix(time)} #a bert action winkt", Module + "END 1 0");
        var hits = await search;
        Assert.Equal([(7L, "#a", "<bert> zwei  wörter: ja"), (3L, "#a", "* bert winkt")], hits.Select(h => (h.Id, h.Window, h.Text)));
        Assert.DoesNotContain(session.Conversations, c => c.Name.StartsWith('*'));
    });

    [Fact]
    public void Archive_hits_are_merged_with_local_ones() => UiThread.Run(async () =>
    {
        var (session, _) = await Attached();
        var now = DateTime.Now;
        var local = new List<HistoryHit> { new(session.Status.Name, "#a", now, "<bert> schon da") };
        var merged = HistorySearch.WithArchivesAsync(Task.FromResult(local), [session], "da", 10, default);
        // Ohne die Abweichung der Uhren, damit die Zeiten vergleichbar sind.
        var offset = new DateTimeOffset(2026, 12, 24, 9, 0, 0, TimeSpan.Zero) - DateTimeOffset.UtcNow;
        var bouncer = new DateTimeOffset(now).Add(offset).ToUnixTimeMilliseconds();
        await Receive(session, Module + $"HIT 1 7 {bouncer} #A bert msg schon da", Module + $"HIT 1 2 {bouncer - 86_400_000} #a bert msg früher da", Module + "END 1 0");
        var hits = await merged;
        Assert.Equal(["<bert> schon da", "<bert> früher da"], hits.Select(h => h.Text));
        Assert.Equal((null, session, 2L), (hits[0].Archive, hits[1].Archive, hits[1].Row));

        var context = HistorySearch.ContextAsync(hits[1]);
        await Receive(session, Module + $"HIT 2 1 {bouncer} #a bert msg davor", Module + $"HIT 2 2 {bouncer} #a bert msg früher da", Module + "END 2 0");
        Assert.Equal([1L, 2L], (await context).Select(h => h.Row));
    });

    [Fact]
    public void Older_messages_are_put_on_top() => UiThread.Run(async () =>
    {
        var (session, sent) = await Attached();
        var channel = session.Conversations.Single(c => c.Name == "#a");
        var added = 0;
        session.LineAdded += (_, _) => added++;
        await Receive(session, Now + ":bert!b@h PRIVMSG #a :live");
        var live = new DateTimeOffset(2026, 12, 24, 9, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var shown = channel.Lines.Count;
        added = 0;
        var load = session.LoadOlderAsync(channel);
        Assert.StartsWith("PRIVMSG *modernirc :BEFORE 1 100 #a ", sent.Single());
        var offset = new DateTimeOffset(2026, 12, 24, 9, 0, 0, TimeSpan.Zero) - DateTimeOffset.UtcNow;
        var now = DateTimeOffset.UtcNow.Add(offset).ToUnixTimeMilliseconds();
        // Die neueste zuerst. Die erste steht schon da.
        await Receive(session, Module + $"HIT 1 9 {now} #a bert msg live", Module + $"HIT 1 5 {live - 86_400_000} #a anna msg gestern ich",
            Module + $"HIT 1 4 {live - 86_401_000} #a bert msg gestern", Module + "END 1 0");
        Assert.Equal(2, await load);
        Assert.Equal(["gestern", "gestern ich"], channel.Lines.Take(2).Select(l => l.Text));
        Assert.Equal(LineKind.OwnMessage, channel.Lines[1].Kind);
        Assert.Equal(shown + 2, channel.Lines.Count);
        Assert.True(channel.Lines[2].StartsDay);
        Assert.Equal(0, added);
        // Mehr gibt es nicht.
        Assert.False(session.HasOlder(channel));
    });

    [Fact]
    public void Silent_module_gives_no_hits() => UiThread.Run(async () =>
    {
        var (session, _) = await Attached();
        Assert.Empty(await session.SearchArchiveAsync("hallo", 10, default));
    });

    [Fact]
    public void Answers_to_typed_commands_are_shown() => UiThread.Run(async () =>
    {
        var (session, _) = await Attached();
        await Receive(session, Now + Module + "Archive on: 3 messages");
        Assert.Contains(session.Conversations.Single(c => c.Name == "*modernirc").Lines, l => l.Text.StartsWith("Archive on"));
    });
}

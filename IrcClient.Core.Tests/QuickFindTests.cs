using Xunit;

namespace IrcClient.Core.Tests;

public sealed class QuickFindTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"irc-suche-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    [Fact]
    public void Better_matches_score_higher()
    {
        int[] scores = [QuickFind.Score("irc", "#irc"), QuickFind.Score("irc", "#ircuser"), QuickFind.Score("irc", "#modern-irc"), QuickFind.Score("irc", "#xirc"), QuickFind.Score("mic", "#modern-irc")];
        Assert.Equal(scores.OrderDescending(), scores);
        Assert.True(scores[^1] > 0);
        Assert.Equal(0, QuickFind.Score("xyz", "#irc"));
    }

    [Fact]
    public void Every_listed_command_is_in_the_help() =>
        Assert.All(QuickFind.Commands.Where(c => c.Name != "help"), c => Assert.Matches($@"/{c.Name}\b", IrcSession.Help));

    private void Log(string network, string window, string day, params string[] rows)
    {
        var folder = Path.Combine(_root, network, window);
        Directory.CreateDirectory(folder);
        File.WriteAllLines(Path.Combine(folder, day + ".log"), rows);
    }

    [Fact]
    public async Task Finds_all_words_in_logs_newest_first()
    {
        Log("libera", "#a", "2026-05-01", "[10:00:00] <Ann> Der Server läuft", "[10:01:00] *** Bob betritt den Server");
        Log("libera", "x%2fy", "2026-05-02", "[09:00:00] <Bob> server neu, läuft wieder", "kaputt", "[09:01:00] <Bob> Server");
        Log("libera", "#a", "notizen", "[10:00:00] <Ann> Server läuft");

        var hits = await HistorySearch.RunAsync(_root, [], "LÄUFT server", 50, default);

        Assert.Equal([("x/y", "<Bob> server neu, läuft wieder"), ("#a", "<Ann> Der Server läuft")], hits.Select(h => (h.Window, h.Text)));
        Assert.Equal(new DateTime(2026, 5, 2, 9, 0, 0), hits[0].Time);
        Assert.Single(await HistorySearch.RunAsync(_root, [], "server", 1, default));
        Assert.Empty(await HistorySearch.RunAsync(_root, [], " ", 50, default));
        Assert.Empty(await HistorySearch.RunAsync(Path.Combine(_root, "fehlt"), [], "server", 50, default));
    }

    [Fact]
    public async Task Open_chats_are_searched_and_not_listed_twice()
    {
        var session = new IrcSession(new IrcSessionOptions("localhost", 6667, false, "ich"));
        var line = new ChatLine(LineKind.Message, "Ann", "Hallo \u0002We\u0002lt");
        Log("netz", "#a", line.Time.ToString("yyyy-MM-dd"), $"[{line.Time:HH:mm:ss}] <Ann> Hallo Welt", $"[{line.Time:HH:mm:ss}] <Bob> Welt");

        var hits = await HistorySearch.RunAsync(_root, [(session.Status, "Netz", "#A", [line])], "welt", 50, default);

        Assert.Equal(2, hits.Count);
        Assert.Same(line, Assert.Single(hits, h => h.Line is not null).Line);
        Assert.Equal("<Bob> Welt", Assert.Single(hits, h => h.Path is not null).Text);
    }

    [Fact]
    public async Task Context_shows_the_lines_around_a_hit()
    {
        Log("netz", "#a", "2026-05-01", [.. Enumerable.Range(0, 60).Select(i => $"[10:00:{i:00}] <Ann> Zeile {i}")]);
        var hit = Assert.Single(await HistorySearch.RunAsync(_root, [], "zeile 30", 50, default));
        var context = await HistorySearch.ContextAsync(hit, 2);
        Assert.Equal(["<Ann> Zeile 28", "<Ann> Zeile 29", "<Ann> Zeile 30", "<Ann> Zeile 31", "<Ann> Zeile 32"], context.Select(c => c.Text));
    }
}

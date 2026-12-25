namespace IrcClient.Core.Tests;

public sealed class MediaGalleryTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("medien").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Theory]
    [InlineData("https://example.org/a.JPG?x=1", MediaKind.Image)]
    [InlineData("https://example.org/a.webm", MediaKind.Video)]
    [InlineData("https://youtu.be/dQw4w9WgXcQ", MediaKind.Video)]
    [InlineData("https://example.org/a.tar.gz", MediaKind.File)]
    [InlineData("https://example.org/seite", MediaKind.Link)]
    [InlineData("https://example.org/a.html", MediaKind.Link)]
    public void Classifies_links_by_their_address(string link, MediaKind kind) => Assert.Equal(kind, MediaGallery.Classify(new(link)));

    private void Log(string network, string window, string day, params string[] rows)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, network, window)).FullName;
        File.WriteAllLines(Path.Combine(folder, day + ".log"), rows);
    }

    private Task<List<MediaItem>> Collect(int limit = 100, params ChatLine[] open) =>
        MediaGallery.CollectAsync(_root, null!, "Netz", "#Kanal", open, limit, default);

    [Fact]
    public async Task Reads_only_the_logs_of_this_channel_newest_first()
    {
        Log("netz", "#kanal", "2026-01-01",
            "[10:00:00] <anna> https://example.org/alt.png und https://example.org/b.zip",
            "[10:01:00] *** bob setzt das Thema: https://example.org/thema",
            "[10:02:00] * carl zeigt https://example.org/c",
            "[10:03:00] -dora- https://example.org/d");
        Log("netz", "#kanal", "2026-01-02", "[09:00:00] <erik> nochmal https://example.org/alt.png");
        Log("netz", "#anderer", "2026-01-03", "[09:00:00] <x> https://example.org/fremd");
        Log("anderes", "#kanal", "2026-01-03", "[09:00:00] <x> https://example.org/fremd2");

        var items = await Collect();

        Assert.Equal(["erik", "dora", "carl", "anna"], items.Select(i => i.Nick));
        Assert.Equal(["/alt.png", "/d", "/c", "/b.zip"], items.Select(i => i.Link.AbsolutePath));
        Assert.Equal(0, items[0].Source.Row);
        Assert.NotNull(items[0].Source.Path);
    }

    [Fact]
    public async Task Open_lines_win_over_the_log_and_encrypted_ones_stay_out()
    {
        var line = new ChatLine(LineKind.Message, "anna", "https://example.org/a.png");
        var secret = new ChatLine(LineKind.Message, "anna", "https://example.org/geheim") { IsEncrypted = true };
        Log("netz", "#kanal", $"{line.Time:yyyy-MM-dd}", $"[{line.Time:HH:mm:ss}] <anna> https://example.org/a.png");

        var item = Assert.Single(await Collect(open: [line, secret]));

        Assert.Same(line, item.Source.Line);
    }

    [Fact]
    public async Task Ignores_the_quote_of_a_reply_and_keeps_to_the_limit()
    {
        Log("netz", "#kanal", "2026-01-01",
            "[10:00:00] <anna> https://example.org/1 https://example.org/2",
            "[10:01:00] <bob> ↩ anna \"https://example.org/abgeschnit…\": schön");

        Assert.Equal(["/1", "/2"], (await Collect()).Select(i => i.Link.AbsolutePath));
        Assert.Single(await Collect(limit: 1));
    }
}

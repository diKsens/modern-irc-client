namespace IrcClient.Core.Tests;

public class TextPreviewTests
{
    [Theory]
    [InlineData("https://dpaste.com/ABC123XY", "https://dpaste.com/ABC123XY.txt")]
    [InlineData("https://dpaste.com/ABC123XY-preview", "https://dpaste.com/ABC123XY.txt")]
    [InlineData("https://z.example/u/a.py", "https://z.example/raw/a.py")]
    [InlineData("https://z.example/sub/view/a.md?x=1", "https://z.example/sub/raw/a.md")]
    [InlineData("https://z.example/u/a.png", null)]
    [InlineData("https://dpaste.com/help/", null)]
    public void Finds_the_raw_text(string link, string? raw) => Assert.Equal(raw, TextPreview.RawAddress(new(link))?.AbsoluteUri);

    [Fact]
    public void Removes_what_would_disguise_code()
    {
        Assert.Equal("a\nb    c", TextPreview.Decode("\uFEFFa\r\nb\t\u202Ec\u001b\n"u8.ToArray(), null));
        Assert.Null(TextPreview.Decode([1, 0, 2], null));
    }

    [Fact]
    public void Colors_code_without_changing_it()
    {
        const string code = "// Kommentar \"x\"\nvar a = \"// kein Kommentar\" + 12;";
        var spans = CodeColors.Split(code, "cs");
        Assert.Equal(code, string.Concat(spans.Select(s => s.Text)));
        Assert.Equal([CodeToken.Comment, CodeToken.Keyword, CodeToken.Text, CodeToken.Number], spans.Where(s => s.Token != CodeToken.Plain).Select(s => s.Token));
        var diff = CodeColors.Split("+neu\n-alt", "diff");
        Assert.Equal([CodeToken.Added, CodeToken.Removed], diff.Select(s => s.Token));
    }

    [Fact]
    public void Reads_markdown_and_never_loads_images()
    {
        var blocks = Markdown.Parse("# Titel\n\nErste\nZeile\n- **fett**\n> Zitat\n```py\nx = 1\n```");
        Assert.Equal([BlockKind.Heading, BlockKind.Paragraph, BlockKind.Item, BlockKind.Quote, BlockKind.Code], blocks.Select(b => b.Kind));
        Assert.Equal(("Erste Zeile", "py"), (blocks[1].Text, blocks[4].Marker));
        var image = Markdown.Inline("![Zähler](https://spur.example/p.gif)").Single();
        Assert.Equal((SpanStyle.Image, "Zähler (spur.example)"), (image.Style, image.Text));
        var script = Markdown.Inline("[hier](javascript:alert)").Single();
        Assert.Null(script.Link);
        Assert.Equal("<b>x</b>", Markdown.Inline("<b>x</b>").Single().Text);
    }
}

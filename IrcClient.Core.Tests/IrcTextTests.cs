using System.Text;

namespace IrcClient.Core.Tests;

public class IrcTextTests
{
    [Fact]
    public void Input_shows_symbols_and_sends_codes()
    {
        const string raw = "\u0002a\u001Db\u001Fc\u001Ed\u000304,08e\u000Ff\u0016g\u0011h\u0004FF0000i";
        var shown = IrcText.ToInput(raw);

        Assert.Equal("ⒷaⒾbⓊcⓈdⒸ04,08eⓄfⓇgⓂhⒽFF0000i", shown);
        Assert.Equal(raw, IrcText.FromInput(shown));
        Assert.Equal("Zeile\r\nzwei\t!", IrcText.ToInput("Zeile\r\nzwei\t!"));
    }

    [Fact]
    public void Parses_prefix_command_and_trailing()
    {
        var m = IrcMessage.Parse(":nick!user@host PRIVMSG #c :hallo : welt\r\n")!;
        Assert.Equal("nick", m.Nick);
        Assert.Equal("PRIVMSG", m.Command);
        Assert.Equal(["#c", "hallo : welt"], m.Parameters);
    }

    [Theory]
    [InlineData("")]
    [InlineData(":nurprefix")]
    [InlineData(":prefix ")]
    public void Ignores_broken_lines(string line) => Assert.Null(IrcMessage.Parse(line));

    [Fact]
    public void Keeps_empty_trailing_parameter() => Assert.Equal(["#c", ""], IrcMessage.Parse("TOPIC #c :")!.Parameters);

    [Fact]
    public void Parses_colors_and_styles()
    {
        var segments = IrcText.Parse("a\x03" + "4,12rot\x03 \x02" + "fett\x0F ende");
        Assert.Equal(["a", "rot", " ", "fett", " ende"], segments.Select(s => s.Text));
        Assert.Equal((4, 12), (segments[1].Style.Foreground, segments[1].Style.Background));
        Assert.True(segments[3].Style.Bold);
        Assert.Equal(default, segments[4].Style);
    }

    [Fact]
    public void Color_followed_by_comma_text_keeps_comma() => Assert.Equal("rot, blau", IrcText.Strip("\x03" + "4rot, blau"));

    [Fact]
    public void Finds_links_without_trailing_punctuation()
    {
        var link = IrcText.Parse("Siehe https://example.org/a_(b). Danke").Single(s => s.Link is not null);
        Assert.Equal("https://example.org/a_(b)", link.Text);
    }

    [Fact]
    public void Does_not_link_other_schemes() => Assert.DoesNotContain(IrcText.Parse("file:///etc javascript:x"), s => s.Link is not null);

    [Fact]
    public void Splits_by_utf8_bytes_without_losing_text()
    {
        var text = string.Join(' ', Enumerable.Repeat("grüße👋", 60));
        var parts = IrcText.Split(text, 100).ToList();
        Assert.All(parts, p => Assert.InRange(Encoding.UTF8.GetByteCount(p), 1, 100));
        Assert.Equal(text, string.Join(' ', parts));
        Assert.Equal(new string('ü', 99), string.Concat(IrcText.Split(new string('ü', 99), 11)));
    }

    [Theory]
    [InlineData("erik: hallo", true)]
    [InlineData("hallo \x02" + "Erik\x02!", true)]
    [InlineData("erik_ ist da", false)]
    [InlineData("xerik", false)]
    public void Detects_mentions(string text, bool expected) => Assert.Equal(expected, IrcText.Mentions(text, "Erik"));

    [Fact]
    public void Falls_back_to_latin1()
    {
        Assert.Equal("grüße", IrcConnection.Decode("grüße"u8));
        Assert.Equal("grüße", IrcConnection.Decode(Encoding.Latin1.GetBytes("grüße")));
    }
}

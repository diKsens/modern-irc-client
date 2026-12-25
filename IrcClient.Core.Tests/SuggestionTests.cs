using System.Text;

namespace IrcClient.Core.Tests;

public class SuggestionTests
{
    private static SuggestionList? For(string text, int? caret = null) =>
        SuggestionList.For(text, caret ?? text.Length, () => ["zoe", "anna", "Anton", "anna"], () => ["#test", "#technik"], () => ["ki", "join"]);

    private static string[] Titles(string text) => [.. For(text)?.Items.Select(i => i.Title) ?? []];

    [Fact]
    public void Commands_only_at_the_start_and_until_complete()
    {
        Assert.Equal(["/kick nick [Grund]", "/ki"], Titles("/k"));
        Assert.Empty(Titles("/kick"));
        Assert.Empty(Titles("hallo /k"));
        Assert.Empty(Titles("//k"));
        Assert.Empty(Titles("/kick an"));
        Assert.Equal(["/join"], Titles("/joi")); // Ein eigener Alias verdeckt den eingebauten Befehl.
        Assert.False(For("/k")!.AcceptsEnter);
    }

    [Fact]
    public void Nicks_and_channels_replace_the_word_at_the_caret()
    {
        var list = For("@an")!;
        Assert.Equal(["anna", "Anton"], list.Items.Select(i => i.Title));
        Assert.Equal(("anna: ", 6), list.Apply("@an", list.Items[0]));

        list = For("frag @an bitte", 8)!;
        Assert.Equal(("frag Anton bitte", 11), list.Apply("frag @an bitte", list.Items[1]));

        Assert.Equal(["#test", "#technik"], Titles("komm in #te"));
        Assert.Empty(Titles("#test"));
        Assert.Empty(Titles("mail an ich@an"));
    }

    [Theory]
    [InlineData(":D"), InlineData(":DD"), InlineData(":)"), InlineData(":p"), InlineData("um 10:herz"), InlineData("")]
    public void Smileys_stay_smileys(string text) => Assert.Null(For(text));

    [Fact]
    public void Emojis_are_found_by_german_and_english_names()
    {
        Assert.Contains("🍕 ", For("Lust auf :pizz")!.Items.Select(i => i.Insert));
        Assert.Equal("👍", Emojis.Search("Daumen hoch").First().Text);
        Assert.Equal("👍", Emojis.Search("+1").Concat(Emojis.Search("thumbsup")).First().Text);
        Assert.All(Emojis.Groups, g => Assert.Contains(Emojis.All, e => e.Group == g.Id));
        Assert.All(Emojis.All, e => Assert.Contains(Emojis.Groups, g => g.Id == e.Group));
        Assert.True(Emojis.All.Single(e => e.Name == "Flagge: Deutschland").IsCountryFlag);
        Assert.True(Emojis.All.Single(e => e.Name == "Flagge: England").IsCountryFlag);
    }

    [Fact]
    public void Emojis_are_separated_from_text()
    {
        Assert.Equal([("Ja ", false), ("👍🏽❤️", true), (" ok ä 1", false)], Emojis.Separate("Ja 👍🏽❤️ ok ä 1"));
        Assert.Equal([("👨‍👩‍👧", true)], Emojis.Separate("👨‍👩‍👧"));
        Assert.Empty(Emojis.Separate(""));
    }

    [Fact]
    public void Splitting_keeps_combined_emojis_whole()
    {
        const string family = "👨‍👩‍👧"; // 18 Byte
        Assert.Equal([family, family, family], IrcText.Split(family + family + family, 30));
        Assert.All(IrcText.Split(family, 10), part => Assert.InRange(Encoding.UTF8.GetByteCount(part), 1, 10));
    }
}

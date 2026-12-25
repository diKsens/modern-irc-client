namespace IrcClient.Core.Tests;

public class ColorThemeTests
{
    private const string Sample = """
        {
          // Kommentare sind erlaubt.
          "name": "Mein Theme",
          "background": "#2E3440",
          "text": "#E5E9F0",
        }
        """;

    [Fact]
    public void Built_in_themes_are_readable()
    {
        Assert.Equal(ColorTheme.BuiltIn.Count, ColorTheme.BuiltIn.Select(t => t.Name).Distinct().Count());
        Assert.All(ColorTheme.BuiltIn, t =>
        {
            Assert.True(ColorTheme.Contrast(t.Text, t.Background) >= 4.5, t.Name);
            Assert.True(ColorTheme.Contrast(t.Text, t.Panel) >= 4.5, t.Name + " Seitenleiste");
            Assert.True(ColorTheme.Contrast(t.Link, t.Background) >= 4.5, t.Name + " Link");
            Assert.All(t.Nicks, n => Assert.True(ColorTheme.Contrast(n, t.Background) >= 3.5, t.Name + " Nick"));
        });
    }

    [Fact]
    public void Full_and_minimal_theme_load()
    {
        var template = ColorTheme.Parse(Sample, "x");
        Assert.Equal(("Mein Theme", true, 0x2E3440), (template.Name, template.IsDark, template.Background));
        var minimal = ColorTheme.Parse("""{"background":"#FFFFFF","text":"#222222"}""", "datei");
        Assert.Equal(("datei", false), (minimal.Name, minimal.IsDark));
        Assert.NotEmpty(minimal.Nicks);
    }

    [Theory]
    [InlineData("""{"background":"#FFFFFF"}""", "text")]
    [InlineData("""{"background":"rot","text":"#000000"}""", "background")]
    [InlineData("""{"background":5,"text":"#000000"}""", "background")]
    [InlineData("""{"background":"#+12345","text":"#000000"}""", "background")]
    [InlineData("""{"background":"#FFFFFF","text":"#000000","fontSize":"groß"}""", "fontSize")]
    [InlineData("[]", "kein Theme")]
    [InlineData("{", "JSON")]
    public void Mistakes_are_explained(string json, string expected) =>
        Assert.Contains(expected, Assert.Throws<FormatException>(() => ColorTheme.Parse(json, "x")).Message);

    [Fact]
    public void Saved_theme_loads_again()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var theme = ColorTheme.BuiltIn[0] with { Name = "Grün & Blau", Font = "DejaVu Serif", FontSize = 18, Text = 0xFEFEFE };
            var path = theme.Save(folder);
            Assert.Equal("grün---blau.json", Path.GetFileName(path));
            var (found, raw) = ColorTheme.Find(folder, "Grün & Blau")!.Value;
            Assert.Equal(path, found);
            // Die Datei behält die gewählte Farbe, erst die Anzeige macht sie lesbar.
            Assert.Equal((0xFEFEFE, "DejaVu Serif", 18), (raw.Text, raw.Font, raw.FontSize));
            Assert.Equal(theme.Nicks, raw.Nicks);
            Assert.NotEqual(0xFEFEFE, Assert.Single(ColorTheme.LoadFolder(folder, out _)).Text);

            // Ohne Pfad entsteht eine zweite Datei, mit Pfad bleibt der alte Inhalt als Kopie.
            Assert.EndsWith("grün---blau-2.json", theme.Save(folder));
            (theme with { FontSize = 12 }).Save(folder, path);
            Assert.Contains("\"fontSize\": 18", File.ReadAllText(path + ".alt"));
            Assert.Equal(12, ColorTheme.Parse(File.ReadAllText(path), "x").FontSize);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void Unreadable_panel_is_replaced()
    {
        var theme = (ColorTheme.BuiltIn.Single(t => t.Name == "Nord") with { Background = 0xFDF6E3 }).MakeReadable();
        Assert.False(theme.IsDark);
        Assert.True(ColorTheme.Contrast(theme.Text, theme.Panel) >= 4.5);
    }

    [Fact]
    public void Font_size_is_limited()
    {
        var theme = ColorTheme.Parse("""{"background":"#000000","text":"#FFFFFF","fontSize":500}""", "x");
        Assert.Equal((ColorTheme.MaxFontSize, ""), (theme.FontSize, theme.Font));
    }

    [Fact]
    public void Broken_file_does_not_hide_the_others()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "gut.json"), Sample);
            File.WriteAllText(Path.Combine(folder, "kaputt.json"), "{");
            Assert.Single(ColorTheme.LoadFolder(folder, out var errors));
            Assert.StartsWith("kaputt.json", Assert.Single(errors));
        }
        finally { Directory.Delete(folder, true); }
    }
}

using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace IrcClient.Core.Tests;

/// <summary>Die Sprache gilt für den ganzen Prozess, deshalb laufen diese Tests nicht neben anderen.</summary>
[CollectionDefinition(nameof(TextsTests), DisableParallelization = true)]
public sealed class TextsCollection;

[Collection(nameof(TextsTests))]
public sealed partial class TextsTests
{
    private static readonly string[] Projects = ["IrcClient", "IrcClient.Core", "IrcClient.Scripting"];

    private const string Literal = "\"\"\"(?:.*?)\"\"\"|\"(?:[^\"\\\\\r\n]|\\\\.)*\"";

    [GeneratedRegex(@"(?<![\w.])(?:Texts\.)?T\(\s*(?<text>" + Literal + ")", RegexOptions.Singleline)]
    private static partial Regex CallPattern();

    [GeneratedRegex(@"(?<![\w.])(?:Texts\.)?N\([^""\r\n]+?,\s*(?<one>" + Literal + @"),\s*(?<many>" + Literal + ")")]
    private static partial Regex PluralPattern();

    [GeneratedRegex(@"\{local:T Text='(?<text>(?:[^'\\]|\\.)*)'\}")]
    private static partial Regex XamlPattern();

    [GeneratedRegex(@"(?<!\{)\{(\d+)[^{}]*\}")]
    private static partial Regex Placeholder();

    [Fact]
    public void Every_language_has_every_text()
    {
        var used = UsedTexts();
        Assert.True(used.Count > 700, $"Nur {used.Count} Texte gefunden.");
        foreach (var (code, _) in Texts.Available.Where(l => l.Code != "de"))
        {
            var file = Texts.Load(code);
            var missing = used.Where(t => !file.ContainsKey(t)).ToList();
            var unused = file.Keys.Where(k => !k.StartsWith('$') && !used.Contains(k)).ToList();
            Assert.True(missing.Count == 0, $"In {code}.json fehlen:\n{string.Join('\n', missing)}");
            Assert.True(unused.Count == 0, $"In {code}.json sind übrig:\n{string.Join('\n', unused)}");
        }
    }

    [Fact]
    public void Translations_keep_the_placeholders()
    {
        static string Holes(string text) => string.Join(',', Placeholder().Matches(text).Select(m => m.Groups[1].Value).Distinct().Order());

        foreach (var (code, _) in Texts.Available.Where(l => l.Code != "de"))
            foreach (var (german, translated) in Texts.Load(code).Where(t => !t.Key.StartsWith('$')))
            {
                Assert.True(Holes(german) == Holes(translated), $"{code}: {german} → {translated}");
                // Lässt sich die Vorlage nicht füllen, stürzt der Client erst beim Anzeigen ab.
                // Skriptbeispiele enthalten selbst Klammern und werden nie gefüllt, erkennbar daran, dass auch das Deutsche keine Vorlage ist.
                if (Holes(german).Length > 0 && Fills(german)) Assert.True(Fills(translated), $"{code}: {translated}");
            }
    }

    private static bool Fills(string template)
    {
        try { _ = string.Format(CultureInfo.InvariantCulture, template, new object[10]); return true; }
        catch (FormatException) { return false; }
    }

    [Fact]
    public void Switching_the_language_translates_and_falls_back_to_German()
    {
        try
        {
            Texts.Use("en");
            Assert.Equal("Cancel", Texts.T("Abbrechen"));
            Assert.Equal("one minute", Texts.N(1, "eine Minute", "{0} Minuten"));
            Assert.Equal("3 minutes", Texts.N(3, "eine Minute", "{0} Minuten"));
            Assert.Equal("Gibt es nicht 7", Texts.T("Gibt es nicht {0}", 7));
        }
        finally { Texts.Use("de"); }
        Assert.Equal("Abbrechen", Texts.T("Abbrechen"));
    }

    [Theory]
    [InlineData("de-AT", "de")]
    [InlineData("en-GB", "en")]
    [InlineData("fr-FR", "en")]
    public void The_system_language_decides_and_English_is_the_fallback(string system, string expected) =>
        Assert.Equal(expected, Texts.Match(CultureInfo.GetCultureInfo(system)));

    private static HashSet<string> UsedTexts()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "IrcClient.sln"))) root = root.Parent;
        Assert.NotNull(root);

        // Diese Namen werden erst beim Anzeigen übersetzt und stehen deshalb nicht als T("…") im Code.
        var used = new HashSet<string>(ColorTheme.BuiltIn.Select(t => t.Name)) { "Wie das System", "Hell", "Dunkel" };
        foreach (var project in Projects)
        {
            var folder = Path.Combine(root.FullName, project);
            foreach (var file in Directory.GetFiles(folder, "*.cs"))
            {
                var code = File.ReadAllText(file).ReplaceLineEndings("\n");
                used.UnionWith(CallPattern().Matches(code).Select(m => Value(m.Groups["text"].Value)));
                foreach (Match m in PluralPattern().Matches(code))
                {
                    used.Add(Value(m.Groups["one"].Value));
                    used.Add(Value(m.Groups["many"].Value));
                }
            }
            foreach (var file in Directory.GetFiles(folder, "*.xaml"))
                used.UnionWith(XamlPattern().Matches(File.ReadAllText(file))
                    .Select(m => WebUtility.HtmlDecode(m.Groups["text"].Value.Replace("\\'", "'"))));
        }
        return used;
    }

    /// <summary>Der Inhalt eines C#-Literals, wie ihn der Compiler liest.</summary>
    private static string Value(string literal)
    {
        if (!literal.StartsWith("\"\"\"", StringComparison.Ordinal)) return Regex.Unescape(literal[1..^1]);
        var lines = literal.Split('\n')[1..^1];
        var indent = literal.Split('\n')[^1].IndexOf('"');
        return string.Join('\n', lines.Select(l => l.Length >= indent ? l[indent..] : ""));
    }
}

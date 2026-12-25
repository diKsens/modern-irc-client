namespace IrcClient.Core.Tests;

public sealed class PreviewWhitelistTests : IDisposable
{
    private static readonly PreviewChoice Images = new(true, false, false), Pages = new(false, false, true);
    private readonly string _folder = Directory.CreateTempSubdirectory().FullName;
    private string FilePath => Path.Combine(_folder, PreviewWhitelist.FileName);

    public void Dispose() => Directory.Delete(_folder, true);

    private static PreviewWhitelist List(params (string Host, PreviewChoice Choice)[] entries) => new(entries.ToDictionary(e => e.Host, e => e.Choice));

    [Fact]
    public void Reads_simple_and_limited_entries()
    {
        var list = PreviewWhitelist.Parse("""
            whitelist:
              - Example.org   # Kommentar
              - bilder.test: [bilder]
              - seiten.test:
                  - webseiten
              - https://www.link.test/pfad
              - "*.stern.test"
              - münchen.test: url
              - nie.example.org: []
            """, out var errors);
        Assert.Empty(errors);
        Assert.True(list.SameAs(List(("example.org", PreviewChoice.All), ("bilder.test", Images), ("seiten.test", Pages), ("link.test", PreviewChoice.All),
            ("stern.test", PreviewChoice.All), ("xn--mnchen-3ya.test", Pages), ("nie.example.org", default))));
        Assert.True(PreviewWhitelist.Parse("- a.test", out _).SameAs(List(("a.test", PreviewChoice.All)))); // Nur die Liste, ohne Überschrift.
        Assert.Empty(PreviewWhitelist.Parse("whitelist:", out _).Entries);
    }

    [Theory]
    [InlineData("https://example.org/a.png", true)]
    [InlineData("https://tief.unter.example.org/seite", true)]
    [InlineData("http://example.org/a.png", false)]
    [InlineData("https://example.org:8443/a.png", false)]
    [InlineData("https://nichtexample.org/a.png", false)]
    [InlineData("https://nie.example.org/a.png", false)]
    [InlineData("https://bilder.test/a.png", true)]
    [InlineData("https://bilder.test/a.mp4", false)]
    [InlineData("https://bilder.test/unklar", true)]
    public void Decides_by_host_and_kind(string link, bool expected) =>
        Assert.Equal(expected, List(("example.org", PreviewChoice.All), ("nie.example.org", default), ("bilder.test", Images)).MayLoad(new(link)));

    [Fact]
    public void Skips_bad_entries_and_names_them()
    {
        var list = PreviewWhitelist.Parse("whitelist:\n  - gut.test\n  - de\n  - 192.168.0.1\n  - x.test:8080\n  - y.test: [musik]\n  - [a, b]\n  - {a.test: bilder, b.test: bilder}\n", out var errors);
        Assert.Equal(["gut.test"], list.Entries.Keys);
        Assert.Equal(6, errors.Count);
        Assert.StartsWith("Zeile 3: \"de\"", errors[0]);
        Assert.Contains("musik", errors[3]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("nur Text")]
    [InlineData("andere: [a.test]")]
    [InlineData("whitelist: {a: b}")]
    [InlineData("whitelist: [a.test")]
    [InlineData("whitelist:\n\t- a.test")]
    [InlineData("a: &x [b.test]\nwhitelist: *x")]
    public void Unreadable_files_are_refused(string yaml) => Assert.Throws<InvalidDataException>(() => PreviewWhitelist.Parse(yaml, out _));

    [Fact]
    public void Deep_nesting_does_not_crash() => Assert.Throws<InvalidDataException>(() => PreviewWhitelist.Parse(new string('[', 200_000), out _));

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void Changes_keep_comments_and_order(string newLine)
    {
        var yaml = """
            # Meine Liste
            whitelist:
              # Bilder
              - z.test    # bleibt
              - weg.test
              - a.test: [bilder] # warum
              - lang.test:
                  - bilder
                  - videos
              - kaputt

              # Ende
            """.ReplaceLineEndings(newLine);
        var list = List(("z.test", PreviewChoice.All), ("a.test", Pages), ("lang.test", Images), ("neu.test", PreviewChoice.All));
        Assert.Equal("""
            # Meine Liste
            whitelist:
              # Bilder
              - z.test    # bleibt
              - a.test: [webseiten]  # warum
              - lang.test: [bilder]
              - kaputt
              - neu.test

              # Ende
            """.ReplaceLineEndings(newLine), list.UpdateYaml(yaml));
    }

    [Theory]
    [InlineData("whitelist: [a.test, b.test]")]
    [InlineData("whitelist: []")]
    [InlineData("whitelist:")]
    [InlineData("- a.test\n- b.test")]
    [InlineData("whitelist:\n- a.test\n- a.test: [bilder]\nmehr: 1")]
    [InlineData("kein: YAML: hier")]
    public void Any_file_can_be_updated(string yaml)
    {
        foreach (var list in new[] { List(("neu.test", Images)), PreviewWhitelist.Empty, PreviewWhitelist.Default })
            Assert.True(PreviewWhitelist.Parse(list.UpdateYaml(yaml), out _).SameAs(list));
    }

    [Fact]
    public void Default_file_is_created_and_deliberate_removals_stay()
    {
        var file = new WhitelistFile(FilePath);
        Assert.True(file.Current.SameAs(PreviewWhitelist.Default));
        Assert.StartsWith("# Whitelist", File.ReadAllText(FilePath));
        file.Save(file.Current, PreviewWhitelist.Empty);
        Assert.Empty(new WhitelistFile(FilePath).Current.Entries);
    }

    [Fact]
    public void Outside_changes_survive_saving()
    {
        File.WriteAllText(FilePath, "whitelist:\n  - a.test\n  - b.test\n");
        var file = new WhitelistFile(FilePath);
        var before = file.Current;
        File.AppendAllText(FilePath, "  - editor.test\n");
        file.Save(before, List(("b.test", Images), ("dialog.test", PreviewChoice.All)));
        Assert.Equal("whitelist:\n  - b.test: [bilder]\n  - editor.test\n  - dialog.test\n", File.ReadAllText(FilePath));
        Assert.Equal(3, file.Current.Entries.Count);
    }

    [Fact]
    public void Broken_file_loads_nothing_and_is_kept()
    {
        File.WriteAllText(FilePath, "whitelist: [a.test");
        var file = new WhitelistFile(FilePath);
        Assert.Empty(file.Current.Entries);
        Assert.NotEmpty(file.Error);
        file.Save(file.Current, List(("neu.test", PreviewChoice.All)));
        Assert.Equal(("", "whitelist: [a.test"), (file.Error, File.ReadAllText(FilePath + ".defekt")));
        Assert.Equal(["neu.test"], file.Current.Entries.Keys);
    }

    [Fact]
    public void Import_adds_but_never_removes()
    {
        var other = Path.Combine(_folder, "fremd.yaml");
        File.WriteAllText(other, "whitelist: [a.test: [bilder], neu.test]");
        var merged = List(("a.test", Pages), ("b.test", Images)).Merge(WhitelistFile.Import(other, out _));
        Assert.True(merged.SameAs(List(("a.test", new(true, false, true)), ("b.test", Images), ("neu.test", PreviewChoice.All))));
        Assert.ThrowsAny<IOException>(() => WhitelistFile.Import(Path.Combine(_folder, "fehlt.yaml"), out _));
    }
}

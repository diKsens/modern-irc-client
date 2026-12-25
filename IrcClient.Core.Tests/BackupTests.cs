using System.IO.Compression;
using System.Text.Json.Nodes;

namespace IrcClient.Core.Tests;

public sealed class BackupTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory().FullName;
    private string Old => Path.Combine(_root, "alt");
    private string New => Path.Combine(_root, "neu");
    private string Zip => Path.Combine(_root, "sicherung.zip");

    public void Dispose() => Directory.Delete(_root, true);

    private static void Write(string folder, string name, string text)
    {
        var path = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    [Fact]
    public void Moves_everything_except_secrets_and_local_settings()
    {
        Write(Old, "settings.json", """{"Networks":[{"Host":"irc.test"}],"DownloadFolder":"C:\\alt","UpdateSource":"https://fremd.example","DisabledScripts":["a.py"]}""");
        Write(Old, "themes/nacht.json", "{}");
        Write(Old, "scripts/a.py", "neu");
        Write(Old, "lesezeichen.json", "[]");
        Write(Old, "vorschau-whitelist.yaml", "whitelist: []");
        foreach (var secret in new[] { "schluessel.json", "erwaehnungen.json", "logs/x.log" }) Write(Old, secret, "geheim");
        Write(New, "settings.json", """{"Networks":[],"DownloadFolder":"/home/neu","DisabledScripts":["a.py","b.js"]}""");
        Write(New, "scripts/a.py", "alt");
        Write(New, "scripts/b.js", "bleibt");
        Write(New, "schluessel.json", "eigener");

        Backup.Create(Old, Zip);
        using (var zip = ZipFile.OpenRead(Zip))
            Assert.Equal(["lesezeichen.json", "scripts/a.py", "settings.json", "themes/nacht.json", "vorschau-whitelist.yaml"], zip.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal));
        var contents = Backup.Inspect(Zip);
        Assert.Equal((1, "nacht.json", "a.py", true, true), (contents.Networks, Assert.Single(contents.Themes), Assert.Single(contents.Scripts), contents.HasBookmarks, contents.HasWhitelist));

        Backup.Stage(Zip, New);
        Assert.Equal("alt", File.ReadAllText(Path.Combine(New, "scripts/a.py"))); // Erst beim nächsten Start.
        Assert.Contains("eingelesen", Backup.ApplyStaged(New));
        Assert.Null(Backup.ApplyStaged(New));

        var settings = JsonNode.Parse(File.ReadAllText(Path.Combine(New, "settings.json")))!;
        Assert.Equal("irc.test", (string?)settings["Networks"]![0]!["Host"]);
        Assert.Equal("/home/neu", (string?)settings["DownloadFolder"]);
        Assert.Null(settings["UpdateSource"]);
        Assert.Equal(["a.py", "b.js"], settings["DisabledScripts"]!.AsArray().Select(s => (string)s!));
        Assert.Equal(("neu", "bleibt", "eigener"), (File.ReadAllText(Path.Combine(New, "scripts/a.py")), File.ReadAllText(Path.Combine(New, "scripts/b.js")), File.ReadAllText(Path.Combine(New, "schluessel.json"))));
        Assert.Single(Directory.GetFiles(Path.Combine(New, "sicherungen")));
    }

    [Theory]
    [InlineData("""{"Networks":[{"Name":"Netz","Rules":[{"Text":"/join #a"},{"Target":"Dienst","Text":"LOGIN fest"},{"Target":"NickServ","Text":"IDENTIFY $passwort"},{"Text":"/aus","Enabled":false}]}],"CommandShortcuts":[{"Keys":"Ctrl+1","Command":"dcc send x /tmp/y"}]}""",
        "Ctrl+1: /dcc send x /tmp/y|Netz: /join #a|Netz: Nachricht an Dienst: LOGIN …|Netz: Nachricht an NickServ: IDENTIFY $passwort")]
    // Die alte Form ohne Liste führt ihre Regeln ebenfalls aus.
    [InlineData("""{"Host":"irc.test","Rules":[{"Text":"/join #a\u202e\n/quit"}]}""", "irc.test: /join #a  /quit")]
    public void Shows_what_would_run(string settings, string expected)
    {
        Write(Old, "settings.json", settings);
        Backup.Create(Old, Zip);
        Assert.Equal(expected.Split('|'), Backup.Inspect(Zip).Commands);
    }

    [Fact]
    public void Works_on_a_fresh_installation()
    {
        Write(Old, "settings.json", """{"Networks":[]}""");
        Backup.Create(Old, Zip);
        Backup.Stage(Zip, New);
        Assert.Contains("eingelesen", Backup.ApplyStaged(New));
        Assert.True(File.Exists(Path.Combine(New, "settings.json")));
    }

    [Fact]
    public void Dangerous_or_broken_files_do_no_harm()
    {
        using (var zip = ZipFile.Open(Zip, ZipArchiveMode.Create))
            foreach (var name in new[] { "settings.json", "../boese.txt", "scripts/../../boese.txt", "scripts/..\\boese.txt", "scripts/unter/boese.py", "schluessel.json", "/boese.txt" })
                using (var writer = new StreamWriter(zip.CreateEntry(name).Open())) writer.Write("{}");
        Backup.Stage(Zip, New);
        Backup.ApplyStaged(New);
        Assert.Equal(["settings.json"], Directory.GetFiles(New).Select(Path.GetFileName));
        Assert.Empty(Directory.GetFiles(_root, "boese*", SearchOption.AllDirectories));

        File.WriteAllText(Zip, "keine ZIP-Datei");
        Assert.Throws<IOException>(() => Backup.Stage(Zip, New));
        Assert.ThrowsAny<IOException>(() => Backup.Inspect(Path.Combine(_root, "fehlt.zip")));
        File.Delete(Zip);
        using (var zip = ZipFile.Open(Zip, ZipArchiveMode.Create)) zip.CreateEntry("anderes.txt");
        Assert.Throws<IOException>(() => Backup.Inspect(Zip));
    }
}

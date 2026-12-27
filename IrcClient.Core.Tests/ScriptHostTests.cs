using IrcClient.Scripting;

namespace IrcClient.Core.Tests;

public class ScriptHostTests
{
    private const string Python = """
        def cmd(e):
            irc.msg("#c", "%s|%s|%s" % (e.channel, e.text, ",".join(irc.users("#c"))))
        irc.command("probe", cmd)
        irc.on("text", lambda e: e.reply("echo " + e.nick + " " + e.text))
        irc.menu("nicklist", "Punkt", lambda e: irc.exec("/me mag " + e.nick))
        """;
    private const string JavaScript = """
        irc.command("probe", e => irc.msg("#c", `${e.channel}|${e.text}|${irc.users("#c").join(",")}`));
        irc.on("text", e => e.reply("echo " + e.nick + " " + e.text));
        irc.menu("nicklist", "Punkt", e => irc.exec("/me mag " + e.nick));
        """;

    private static void Run(string file, string source, Func<IrcSession, Conversation, List<string>, ScriptManager, Task> test, int seconds = 1) => UiThread.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        await File.WriteAllTextAsync(Path.Combine(folder, file), source);
        var sent = new List<string>();
        var session = new IrcSession(new("irc.test", 6697, true, "erik")) { Outgoing = line => { sent.Add(line); return Task.CompletedTask; } };
        foreach (var line in new[] { ":s 001 erik :Hi", ":erik!d@h JOIN #c", ":s 353 erik = #c :erik bob", ":s 366 erik #c :Ende" })
            await session.HandleAsync(IrcMessage.Parse(line)!);
        var channel = session.Conversations[1];
        sent.Clear();

        using var manager = new ScriptManager(folder, SynchronizationContext.Current!, () => channel) { TimeLimit = TimeSpan.FromSeconds(seconds) };
        manager.Attach(session);
        manager.Load([]);
        await test(session, channel, sent, manager);
        Directory.Delete(folder, true);
    });

    [Theory]
    [InlineData("a.py", Python)]
    [InlineData("a.js", JavaScript)]
    public void Commands_events_and_menus_work(string file, string source) => Run(file, source, async (session, channel, sent, manager) =>
    {
        await UiThread.Until(() => manager.MenuItems(MenuKind.Nicklist).Any() || manager.ErrorOf(file) is not null);
        Assert.Null(manager.ErrorOf(file));
        await session.ExecuteAsync(channel, "/probe äöü 👋");
        await UiThread.Until(() => sent.Count == 1);
        Assert.Equal("PRIVMSG #c :#c|äöü 👋|bob,erik", sent[0]);

        // Text mit Sonderzeichen der Skriptsprachen darf nie ausgeführt werden.
        const string evil = "[irc exec /quit] $x ${y} } { \" ; irc.exec('/quit') \\ #";
        await session.HandleAsync(IrcMessage.Parse($":bob!b@h PRIVMSG #c :{evil}")!);
        await UiThread.Until(() => sent.Count == 2);
        Assert.Equal($"PRIVMSG #c :echo bob {evil}", sent[1]);

        manager.MenuItems(MenuKind.Nicklist).Single().Run(channel, "bob");
        await UiThread.Until(() => sent.Count == 3);
        Assert.Equal("PRIVMSG #c :\u0001ACTION mag bob\u0001", sent[2]);
    });

    [Theory]
    [InlineData("a.py", "def f(e):\n    while True: pass\nirc.command('hang', f)\nirc.command('ok', lambda e: irc.reply('ok'))")]
    [InlineData("a.js", "irc.command('hang', e => { while (true) {} }); irc.command('ok', e => irc.reply('ok'));")]
    public void Endless_loops_are_stopped(string file, string source) => Run(file, source, async (session, channel, sent, manager) =>
    {
        for (var i = 0; i < 100 && !await session.ExecuteAsync(channel, "/hang"); i++) await Task.Delay(100);
        await UiThread.Until(() => manager.ErrorOf(file) is not null);
        Assert.Contains("Abgebrochen", manager.ErrorOf(file));
        await session.ExecuteAsync(channel, "/ok"); // Danach läuft das Skript weiter.
        await UiThread.Until(() => sent.Count == 1);
    });

    [Theory]
    [InlineData("a.py", "x = 1\nfoo()")]
    [InlineData("a.py", "x = 1\ndef (")]
    [InlineData("a.js", "let x = 1;\nfoo();")]
    [InlineData("a.js", "let x = 1;\nlet = (")]
    [InlineData("a.mrc", "\nfoo")]
    public void Errors_name_the_line(string file, string source) => Run(file, source, async (_, _, _, manager) =>
    {
        await UiThread.Until(() => manager.ErrorOf(file) is not null);
        Assert.Matches("(?i)(zeile|line) 2|:2:", manager.ErrorOf(file));
    });

    [Fact]
    public void Templates_load_without_errors()
    {
        foreach (var language in ScriptManager.Languages)
            Run("a" + language.Extension, language.Template, async (session, channel, _, manager) =>
            {
                await Task.Delay(1500);
                Assert.Null(manager.ErrorOf("a" + language.Extension));
            });
    }

    [Theory]
    [InlineData("SKRIPTE.md", "entscheide.py", "statistik.js", "merkzettel.py", "menue.js", "kurzbefehle.mrc",
        "kaffee?", "/entscheide Tee, Tee", "Die Wahl fällt auf: Tee", "/statistik", "/merke", "/merkzettel", "Milch kaufen äöü",
        "irc-merkzettel.txt", "#c: 3 Personen", "☕ bob redet in #c von Kaffee", "/pause", "AWAY :Mittagspause")]
    [InlineData("en/SCRIPTING.md", "decide.py", "talkers.js", "notes.py", "menu.js", "shortcuts.mrc",
        "coffee?", "/decide Tea, Tea", "The choice is: Tea", "/talkers", "/remember", "/notes", "Buy milk äöü",
        "irc-notes.txt", "#c: 3 people", "☕ bob is talking about coffee in #c", "/lunch", "AWAY :Lunch break")]
    public void Examples_in_the_documentation_work(string doc, string decide, string stats, string notes, string menu, string shortcuts,
        string question, string choose, string chosen, string count, string add, string list, string note,
        string noteFile, string members, string coffee, string alias, string away)
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder!.FullName, "IrcClient.sln"))) folder = folder.Parent;
        var parts = File.ReadAllText(Path.Combine(folder.FullName, "docs", doc)).ReplaceLineEndings("\n").Split("\n### ")[1..];
        Assert.Equal(5, parts.Length);
        var home = Directory.CreateTempSubdirectory().FullName; // Der Test schreibt nicht in den Benutzerordner.

        foreach (var part in parts)
        {
            var file = part[..part.IndexOf('\n')];
            var code = part[(part.IndexOf("\n```") + 1)..];
            code = code[(code.IndexOf('\n') + 1)..code.IndexOf("\n```")].Replace("os.path.expanduser(\"~\")", $"r\"{home}\"");
            Run(file, code, async (session, channel, sent, manager) =>
            {
                // Der Befehl kommt erst nach dem Laden an die Reihe, sobald das Skript ihn angemeldet hat.
                await manager.WhenLoadedAsync().WaitAsync(TimeSpan.FromSeconds(60));
                // Ereignisse allein dürfen nichts senden.
                await session.HandleAsync(IrcMessage.Parse(":bob!b@h PRIVMSG #c :" + question)!);
                await session.HandleAsync(IrcMessage.Parse(":anna!a@h JOIN #c")!);
                await Task.Delay(500);
                Assert.Empty(sent);

                if (file == decide)
                {
                    await session.ExecuteAsync(channel, choose);
                    await UiThread.Until(() => sent.Count == 1);
                    Assert.Equal("PRIVMSG #c :" + chosen, sent[0]);
                }
                if (file == stats)
                {
                    await session.ExecuteAsync(channel, count);
                    await UiThread.Until(() => channel.Lines.Any(l => l.Text == "bob: 1"));
                }
                if (file == notes)
                {
                    await session.ExecuteAsync(channel, $"{add} {note}");
                    await session.ExecuteAsync(channel, list);
                    await UiThread.Until(() => channel.Lines.Any(l => l.Text.EndsWith(note)));
                }
                if (file == menu)
                {
                    foreach (var item in manager.MenuItems(MenuKind.Nicklist).ToList()) item.Run(channel, "bob");
                    manager.MenuItems(MenuKind.Channel).Single().Run(channel, "#c");
                    await UiThread.Until(() => channel.Lines.Any(l => l.Text == members));
                    Assert.Equal(["WHOIS bob bob"], sent);
                }
                if (file == shortcuts)
                {
                    Assert.Contains(channel.Lines, l => l.Text == coffee);
                    await session.ExecuteAsync(channel, alias);
                    Assert.Equal([away], sent);
                }
                Assert.Null(manager.ErrorOf(file));
            }, seconds: 5); // Dasselbe Zeitlimit wie im Client.
        }
        Assert.EndsWith(note, File.ReadAllLines(Path.Combine(home, noteFile)).Single());
        Directory.Delete(home, true);
    }
}

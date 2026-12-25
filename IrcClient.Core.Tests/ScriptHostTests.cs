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

    [Fact]
    public void Examples_in_the_documentation_work()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder!.FullName, "IrcClient.sln"))) folder = folder.Parent;
        var parts = File.ReadAllText(Path.Combine(folder.FullName, "docs", "SKRIPTE.md")).ReplaceLineEndings("\n").Split("\n### ")[1..];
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
                await Task.Delay(3000);
                // Ereignisse allein dürfen nichts senden.
                await session.HandleAsync(IrcMessage.Parse(":bob!b@h PRIVMSG #c :kaffee?")!);
                await session.HandleAsync(IrcMessage.Parse(":anna!a@h JOIN #c")!);
                await Task.Delay(500);
                Assert.Empty(sent);

                if (file == "entscheide.py")
                {
                    await session.ExecuteAsync(channel, "/entscheide Tee, Tee");
                    await UiThread.Until(() => sent.Count == 1);
                    Assert.Equal("PRIVMSG #c :Die Wahl fällt auf: Tee", sent[0]);
                }
                if (file == "statistik.js")
                {
                    await session.ExecuteAsync(channel, "/statistik");
                    await UiThread.Until(() => channel.Lines.Any(l => l.Text == "bob: 1"));
                }
                if (file == "merkzettel.py")
                {
                    await session.ExecuteAsync(channel, "/merke Milch kaufen äöü");
                    await session.ExecuteAsync(channel, "/merkzettel");
                    await UiThread.Until(() => channel.Lines.Any(l => l.Text.EndsWith("Milch kaufen äöü")));
                }
                if (file == "menue.js")
                {
                    foreach (var item in manager.MenuItems(MenuKind.Nicklist).ToList()) item.Run(channel, "bob");
                    manager.MenuItems(MenuKind.Channel).Single().Run(channel, "#c");
                    await UiThread.Until(() => channel.Lines.Any(l => l.Text == "#c: 3 Personen"));
                    Assert.Equal(["WHOIS bob bob"], sent);
                }
                if (file == "kurzbefehle.mrc")
                {
                    Assert.Contains(channel.Lines, l => l.Text == "☕ bob redet in #c von Kaffee");
                    await session.ExecuteAsync(channel, "/pause");
                    Assert.Equal(["AWAY :Mittagspause"], sent);
                }
                Assert.Null(manager.ErrorOf(file));
            }, seconds: 5); // Dasselbe Zeitlimit wie im Client.
        }
        Assert.EndsWith("Milch kaufen äöü", File.ReadAllLines(Path.Combine(home, "irc-merkzettel.txt")).Single());
        Directory.Delete(home, true);
    }
}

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
    private const string Tcl = """
        proc cmd {nick channel text} { irc msg #c "$channel|$text|[join [irc users #c] ,]" }
        irc command probe cmd
        proc text {nick channel text} { irc reply "echo $nick $text" }
        irc on text text
        proc punkt {nick channel text} { irc exec "/me mag $nick" }
        irc menu nicklist Punkt punkt
        """;

    private static void Run(string file, string source, Func<IrcSession, Conversation, List<string>, ScriptManager, Task> test) => UiThread.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        await File.WriteAllTextAsync(Path.Combine(folder, file), source);
        var sent = new List<string>();
        var session = new IrcSession(new("irc.test", 6697, true, "erik")) { Outgoing = line => { sent.Add(line); return Task.CompletedTask; } };
        foreach (var line in new[] { ":s 001 erik :Hi", ":erik!d@h JOIN #c", ":s 353 erik = #c :erik bob", ":s 366 erik #c :Ende" })
            await session.HandleAsync(IrcMessage.Parse(line)!);
        var channel = session.Conversations[1];
        sent.Clear();

        using var manager = new ScriptManager(folder, SynchronizationContext.Current!, () => channel) { TimeLimit = TimeSpan.FromSeconds(1) };
        manager.Attach(session);
        manager.Load([]);
        await test(session, channel, sent, manager);
        Directory.Delete(folder, true);
    });

    [Theory]
    [InlineData("a.py", Python)]
    [InlineData("a.js", JavaScript)]
    [InlineData("a.tcl", Tcl)]
    public void Commands_events_and_menus_work(string file, string source) => Run(file, source, async (session, channel, sent, manager) =>
    {
        await UiThread.Until(() => manager.MenuItems(MenuKind.Nicklist).Any() || manager.ErrorOf(file) is not null);
        Assert.Null(manager.ErrorOf(file));
        await session.ExecuteAsync(channel, "/probe äöü 👋");
        await UiThread.Until(() => sent.Count == 1);
        Assert.Equal("PRIVMSG #c :#c|äöü 👋|bob,erik", sent[0]);

        // Text mit Sonderzeichen aller drei Sprachen darf nie ausgeführt werden.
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
    [InlineData("a.tcl", "proc hang {n c t} { while {1} {} }\nproc ok {n c t} { irc reply ok }\nirc command hang hang\nirc command ok ok")]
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
    [InlineData("a.tcl", "set x 1\nfoo")]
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
}

using System.Text.Json;

namespace IrcClient.Core.Tests;

public class ConnectRuleTests
{
    private static (IrcSession Session, List<string> Sent) Make(string? password, params ConnectRule[] rules) => Make(password, "", rules);

    private static (IrcSession Session, List<string> Sent) Make(string? password, string account, ConnectRule[] rules)
    {
        var sent = new List<string>();
        return (new(new("irc.test", 6697, true, "anna") { AccountPassword = password, Account = account, UseSasl = false, Rules = rules, Channels = ["#a"] })
        {
            Outgoing = line => { sent.Add(line); return Task.CompletedTask; }, RuleSecond = TimeSpan.FromMilliseconds(100),
        }, sent);
    }

    private static async Task Receive(IrcSession session, params string[] lines)
    {
        foreach (var line in lines) await session.HandleAsync(IrcMessage.Parse(line)!);
    }

    private static ConnectRule Template(string name) => ConnectRule.Templates.Single(t => t.Name.StartsWith(name));

    [Theory]
    [InlineData("NickServ", "", "PRIVMSG NickServ :IDENTIFY ge$me")]
    [InlineData("NickServ", "konto", "PRIVMSG NickServ :IDENTIFY konto ge$me")]
    [InlineData("Q", "", "PRIVMSG Q@CServe.quakenet.org :AUTH anna ge$me")]
    [InlineData("X", "konto", "PRIVMSG x@channels.undernet.org :LOGIN konto ge$me")]
    [InlineData("AuthServ", "konto", "PRIVMSG AuthServ@Services.GameSurge.net :AUTH konto ge$me")]
    public void Templates_log_in_before_joining(string name, string account, string expected) => UiThread.Run(async () =>
    {
        Assert.All(ConnectRule.Templates, t => Assert.Null(t.Check()));
        var (session, sent) = Make("ge$me", account, [Template(name)]); // Das Passwort selbst bleibt unverändert.
        await Receive(session, ":s 001 anna :Hi");
        await UiThread.Until(() => sent.Contains("JOIN #a"));
        Assert.Equal([expected, "JOIN #a"], sent);
        Assert.DoesNotContain(session.Status.Lines, l => l.Text.Contains("ge$me"));
    });

    [Fact]
    public void Rules_run_in_order_around_joining() => UiThread.Run(async () =>
    {
        var (session, sent) = Make(null,
            new() { Text = "/raw PRIVMSG ChanServ :OP #a $me", AfterJoin = true },
            new() { Text = "/mode $me +x" },
            new() { Target = "Bot", Text = "hallo" },
            new() { Target = "Aus", Text = "nie", Enabled = false });
        await Receive(session, ":s 001 anna :Hi");
        Assert.Equal(["MODE anna +x", "PRIVMSG Bot :hallo", "JOIN #a", "PRIVMSG ChanServ :OP #a anna"], sent);
    });

    [Fact]
    public void Waiting_does_not_block_the_connection() => UiThread.Run(async () =>
    {
        var (session, sent) = Make(null, new ConnectRule { Target = "Bot", Text = "hallo", WaitSeconds = 3 });
        await Receive(session, ":s 001 anna :Hi", "PING :x");
        Assert.Equal(["PRIVMSG Bot :hallo", "PONG :x"], sent);
        await UiThread.Until(() => sent.Contains("JOIN #a"));
    });

    [Fact]
    public void Without_password_only_login_rules_are_skipped() => UiThread.Run(async () =>
    {
        var (session, sent) = Make(null, Template("Q"), new() { Text = "/mode $me +x" });
        await Receive(session, ":s 001 anna :Hi");
        Assert.Equal(["MODE anna +x", "JOIN #a"], sent);
        Assert.Contains(session.Status.Lines, l => l.Text.Contains("kein Passwort"));
        Assert.DoesNotContain(session.Status.Lines, l => l.Kind == LineKind.Error);
    });

    [Fact]
    public void Sasl_login_skips_only_login_rules() => UiThread.Run(async () =>
    {
        var sent = new List<string>();
        var session = new IrcSession(new("irc.test", 6697, true, "anna") { AccountPassword = "geheim", Rules = [ConnectRule.NickServ, new() { Text = "/mode $me +x" }] })
        {
            Outgoing = line => { sent.Add(line); return Task.CompletedTask; },
        };
        await session.RegisterAsync();
        await Receive(session, ":s CAP * LS :sasl", ":s CAP * ACK :sasl", "AUTHENTICATE +", ":s 903 anna :ok", ":s 001 anna :Hi");
        Assert.Contains("MODE anna +x", sent);
        Assert.DoesNotContain(sent, l => l.Contains("IDENTIFY"));
    });

    [Fact]
    public void A_broken_rule_does_not_stop_the_others() => UiThread.Run(async () =>
    {
        var (session, sent) = Make("geheim",
            new() { Name = "Falsch", Target = "#a", Text = "$passwort" },
            new() { Name = "Unbekannt", Text = "/gibtsnicht" },
            new() { Text = "/raw AUTH $konto $passwort" });
        await Receive(session, ":s 001 anna :Hi");
        Assert.Equal(["AUTH anna geheim", "JOIN #a"], sent);
        Assert.Equal(2, session.Status.Lines.Count(l => l.Kind == LineKind.Error));
        Assert.DoesNotContain(session.Status.Lines, l => l.Text.Contains("geheim"));
    });

    [Theory]
    [InlineData("", "")]
    [InlineData("", "hallo")]
    [InlineData("", "/msg bob $passwort")]
    [InlineData("#a", "$passwort")]
    [InlineData("@#a", "$passwort")]
    [InlineData("Q,eve", "AUTH $passwort")]
    [InlineData("Q eve", "AUTH $passwort")]
    [InlineData("Q", "AUTH\r\nQUIT")]
    public void Unsafe_rules_are_refused(string target, string text) => Assert.NotNull(new ConnectRule { Target = target, Text = text }.Check());

    [Fact]
    public void Passwords_for_own_services_are_not_shown() => UiThread.Run(async () =>
    {
        var (session, _) = Make(null, new ConnectRule { Target = "Wache@dienst.test", Text = "LOGIN $passwort" });
        await Receive(session, ":s 001 anna :Hi");
        await session.ExecuteAsync(session.Status, "/msg Wache LOGIN geheim");
        await session.ExecuteAsync(session.Status, "/msg Q@CServe.quakenet.org AUTH anna geheim");
        await session.ExecuteAsync(session.OpenQuery("wache"), "LOGIN geheim");
        Assert.DoesNotContain(session.Conversations.SelectMany(c => c.Lines), l => l.Text.Contains("geheim"));
        await session.ExecuteAsync(session.Status, "/msg bob hallo");
        Assert.Contains("hallo", session.Status.Lines[^1].Text);
    });

    [Fact]
    public void Rules_survive_saving()
    {
        var rule = new ConnectRule { Name = "Q", Target = "Q@x", Text = "AUTH $passwort", AfterJoin = true, WaitSeconds = 4, Enabled = false };
        Assert.Equal(rule, JsonSerializer.Deserialize<ConnectRule>(JsonSerializer.Serialize(rule)));
    }
}

using System.Text;

namespace IrcClient.Core.Tests;

public class SaslTests
{
    private static (IrcSession Session, List<string> Sent) Make(string password = "geheim", string account = "", bool useSasl = true, bool withNickServ = true)
    {
        var sent = new List<string>();
        var session = new IrcSession(new("irc.test", 6697, true, "anna") { AccountPassword = password, Account = account, UseSasl = useSasl, Rules = withNickServ ? [ConnectRule.NickServ] : [], Channels = ["#a"] })
        {
            Outgoing = line => { sent.Add(line); return Task.CompletedTask; }, SaslWait = TimeSpan.FromMilliseconds(100),
        };
        return (session, sent);
    }

    private static async Task Receive(IrcSession session, params string[] lines)
    {
        foreach (var line in lines) await session.HandleAsync(IrcMessage.Parse(line)!);
    }

    [Fact]
    public void Logs_in_before_joining() => UiThread.Run(async () =>
    {
        var (session, sent) = Make(account: "konto");
        await session.RegisterAsync();
        Assert.Equal("CAP LS 302", sent[0]);
        Assert.StartsWith("NICK", sent[1]);
        sent.Clear();
        await Receive(session, ":s CAP * LS :sasl server-time");
        Assert.Equal(["CAP REQ :sasl", "CAP REQ :server-time"], sent);
        sent.Clear();
        await Receive(session, ":s CAP * ACK :server-time", ":s CAP * ACK :sasl", "AUTHENTICATE +", ":s 900 anna a!b@c konto :ok", ":s 903 anna :ok", ":s 001 anna :Hi");
        Assert.Equal(["AUTHENTICATE PLAIN", "AUTHENTICATE " + Convert.ToBase64String(Encoding.UTF8.GetBytes("\0konto\0geheim")), "CAP END", "JOIN #a"], sent);
    });

    [Theory]
    [InlineData("anna/libera", "YW5uYS9saWJlcmE=")]
    [InlineData("", "+")]
    public void Certificate_without_password_uses_external(string account, string sentAccount) => UiThread.Run(async () =>
    {
        var sent = new List<string>();
        var session = new IrcSession(new("irc.test", 6697, true, "anna") { ClientCertificate = "client.pem", Account = account })
        {
            Outgoing = line => { sent.Add(line); return Task.CompletedTask; },
        };
        await session.RegisterAsync();
        await Receive(session, ":s CAP * LS :sasl");
        Assert.Contains("CAP REQ :sasl", sent);
        sent.Clear();
        await Receive(session, ":s CAP * ACK :sasl", "AUTHENTICATE +");
        Assert.Equal(["AUTHENTICATE EXTERNAL", "AUTHENTICATE " + sentAccount], sent);
    });

    [Theory]
    [InlineData(":s CAP * NAK :sasl")]
    [InlineData(":s 421 * CAP :Unknown command")]
    public void Falls_back_to_nickserv(string answer) => UiThread.Run(async () =>
    {
        var (session, sent) = Make();
        await session.RegisterAsync();
        await Receive(session, ":s CAP * LS :sasl", answer, ":s 001 anna :Hi");
        Assert.Contains("PRIVMSG NickServ :IDENTIFY geheim", sent);
        Assert.DoesNotContain(session.Status.Lines, l => l.Kind == LineKind.Error);
    });

    [Fact]
    public void Nickserv_gets_the_password_only_with_a_rule() => UiThread.Run(async () =>
    {
        var (session, sent) = Make(withNickServ: false);
        await session.RegisterAsync();
        await Receive(session, ":s CAP * LS :sasl", ":s CAP * NAK :sasl", ":s 001 anna :Hi");
        Assert.DoesNotContain(sent, l => l.Contains("geheim"));
        Assert.Contains(session.Status.Lines, l => l.Kind == LineKind.Error && l.Text.Contains("NickServ"));

        (session, sent) = Make(useSasl: false);
        await session.RegisterAsync();
        await Receive(session, ":s 001 anna :Hi");
        Assert.Contains("PRIVMSG NickServ :IDENTIFY geheim", sent);
    });

    [Fact]
    public void Wrong_password_is_reported_and_connection_continues() => UiThread.Run(async () =>
    {
        var (session, sent) = Make();
        await session.RegisterAsync();
        await Receive(session, ":s CAP * LS :sasl", ":s CAP * ACK :sasl", "AUTHENTICATE +", ":s 904 anna :SASL authentication failed", ":s 001 anna :Hi");
        Assert.Contains("CAP END", sent);
        Assert.Contains("JOIN #a", sent);
        Assert.DoesNotContain(sent, l => l.Contains("IDENTIFY"));
        Assert.Contains(session.Status.Lines, l => l.Kind == LineKind.Error && l.Text.Contains("abgelehnt"));
        Assert.DoesNotContain(session.Status.Lines, l => l.Text.Contains("geheim"));
    });

    [Fact]
    public void Silent_login_service_does_not_block_the_connection() => UiThread.Run(async () =>
    {
        var (session, sent) = Make();
        await session.RegisterAsync();
        await Receive(session, ":s CAP * LS :sasl", ":s CAP * ACK :sasl");
        await UiThread.Until(() => sent.Contains("CAP END"));
        await Receive(session, ":s 906 anna :aborted", ":s 001 anna :Hi");
        Assert.Contains("PRIVMSG NickServ :IDENTIFY geheim", sent);
    });

    [Theory]
    [InlineData("geheim", false)]
    [InlineData("", true)]
    public void Is_only_used_when_wanted(string password, bool useSasl) => UiThread.Run(async () =>
    {
        var (session, sent) = Make(password, useSasl: useSasl);
        await session.RegisterAsync();
        await Receive(session, ":s CAP * LS :sasl");
        Assert.DoesNotContain("CAP REQ :sasl", sent);
    });

    [Fact]
    public void Open_connection_can_log_in_later() => UiThread.Run(async () =>
    {
        var (session, sent) = Make(password: "");
        await session.RegisterAsync();
        await Receive(session, ":s 001 anna :Hi");
        session.UpdateRules("konto", [ConnectRule.NickServ]);
        await session.LogInAsync("geheim");
        Assert.Equal("PRIVMSG NickServ :IDENTIFY konto geheim", sent[^1]);
        await session.RegisterAsync();
        await Receive(session, ":s CAP * LS :sasl");
        Assert.Contains("CAP REQ :sasl", sent);
    });

    [Fact]
    public void Long_passwords_are_split() => UiThread.Run(async () =>
    {
        // 6 Bytes für "\0anna\0" und 294 für das Passwort ergeben genau 400 Zeichen.
        var (session, sent) = Make(new string('x', 294));
        await session.RegisterAsync();
        await Receive(session, ":s CAP * LS :sasl", ":s CAP * ACK :sasl", "AUTHENTICATE +");
        Assert.Equal(412 + 1, sent[^2].Length);
        Assert.Equal("AUTHENTICATE +", sent[^1]);
    });
}

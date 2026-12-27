using System.Text.RegularExpressions;

namespace IrcClient.Core.Tests;

public partial class ServiceTests
{
    [GeneratedRegex(@"\{(\w+)\??\}")]
    private static partial Regex Placeholder();

    private static IEnumerable<ServicePage> AllPages() =>
        [ServiceCatalog.NickServ(), ServiceCatalog.ChanServ(), ServiceCatalog.QAccount(), ServiceCatalog.QChannel()];

    private static (IrcSession Session, List<string> Sent, List<string> Replies) Make(string host = "irc.test", string account = "")
    {
        var sent = new List<string>();
        var replies = new List<string>();
        var session = new IrcSession(new(host, 6697, true, "anna") { Account = account })
        {
            Outgoing = line => { sent.Add(line); return Task.CompletedTask; },
        };
        session.ServiceReplied += (service, text) => replies.Add($"{service}: {text}");
        return (session, sent, replies);
    }

    private static async Task Receive(IrcSession session, params string[] lines)
    {
        foreach (var line in lines) await session.HandleAsync(IrcMessage.Parse(line)!);
    }

    private static string Build(ServicePage page, string label, Dictionary<string, string> values)
    {
        var (group, action) = page.Groups.SelectMany(g => g.Actions.Select(a => (g, a))).First(x => x.a.Label == label);
        return ServiceCatalog.Build(action.Command, [.. page.Shared, .. group.Fields], key => values.GetValueOrDefault(key, ""));
    }

    [Fact]
    public void Every_placeholder_has_its_field_and_dangers_ask_first()
    {
        foreach (var page in AllPages())
            foreach (var group in page.Groups)
            {
                var keys = page.Shared.Concat(group.Fields).Select(f => f.Key).ToList();
                Assert.Equal(keys.Count, keys.Distinct().Count());
                foreach (var action in group.Actions)
                {
                    Assert.All(Placeholder().Matches(action.Command), m => Assert.Contains(m.Groups[1].Value, keys));
                    if (action.Command.Split(' ')[0] is "DROP" or "RECOVER" or "REMOVEUSER" or "BANCLEAR" or "DEOPALL" || action.Command.EndsWith("-*"))
                        Assert.NotEqual("", action.Confirm);
                }
            }
    }

    [Fact]
    public void Builds_the_documented_commands()
    {
        var cs = ServiceCatalog.ChanServ();
        Assert.Equal("OP #a", Build(cs, "Op holen", new() { ["channel"] = "a" }));
        Assert.Equal("FLAGS #a bob +Oo", Build(cs, "Rolle geben", new() { ["channel"] = "#a", ["who"] = "bob", ["role"] = "+Oo" }));
        Assert.Equal("AKICK #a ADD bob !P zu laut", Build(cs, "Dauerbann", new() { ["channel"] = "#a", ["mask"] = " bob ", ["reason"] = "zu laut" }));
        Assert.Equal("DROP #a", Build(cs, "Registrierung löschen", new() { ["channel"] = "#a" }));
        var ns = ServiceCatalog.NickServ();
        Assert.Equal("IDENTIFY geheim", Build(ns, "Anmelden", new() { ["password"] = "geheim" }));
        Assert.Equal("IDENTIFY konto geheim", Build(ns, "Anmelden", new() { ["account"] = "konto", ["password"] = "geheim" }));
        Assert.Equal("SET PASSWORD neu123", Build(ns, "Passwort ändern", new() { ["new"] = "neu123", ["new2"] = "neu123" }));
        var q = ServiceCatalog.QAccount();
        Assert.Equal("NEWPASS alt neu123 neu123", Build(q, "Passwort ändern", new() { ["old"] = "alt", ["new"] = "neu123", ["new2"] = "neu123" }));
        Assert.Equal("TEMPBAN #a x!*@* 1h", Build(ServiceCatalog.QChannel(), "Bann auf Zeit", new() { ["channel"] = "#a", ["mask"] = "x!*@*", ["duration"] = "1h" }));
    }

    [Theory]
    [InlineData("", "")] // fehlt
    [InlineData("a b", "a b")] // Leerzeichen
    [InlineData("eins", "zwei")] // ungleich
    [InlineData("neu\r\nQUIT", "neu\r\nQUIT")]
    public void Refuses_unusable_input(string first, string second) =>
        Assert.Throws<ArgumentException>(() => Build(ServiceCatalog.NickServ(), "Passwort ändern", new() { ["new"] = first, ["new2"] = second }));

    [Fact]
    public void Free_text_cannot_start_a_second_line() =>
        Assert.Equal("TOPIC #a hallo QUIT", Build(ServiceCatalog.ChanServ(), "Topic setzen", new() { ["channel"] = "#a", ["topic"] = "hallo\r\nQUIT" }));

    [Fact]
    public void Sends_without_showing_and_hides_the_password_in_the_answer() => UiThread.Run(async () =>
    {
        var (session, sent, replies) = Make();
        await Receive(session, ":s 001 anna :Hi", ":s 005 anna NETWORK=Libera.Chat :ok");
        sent.Clear();
        await session.AskServiceAsync("NickServ", "SET PASSWORD sehrgeheim", ["sehrgeheim"]);
        Assert.Equal(["PRIVMSG NickServ :SET PASSWORD sehrgeheim"], sent);
        await Receive(session, ":NickServ!NickServ@services NOTICE anna :Password set to \u0002sehrgeheim\u0002.");
        Assert.Equal(["NickServ: Password set to ••••."], replies);
        Assert.DoesNotContain(session.Conversations.SelectMany(c => c.Lines), l => l.Text.Contains("sehrgeheim"));
        await Receive(session, ":s 401 anna ChanServ :No such nick/channel", ":bob!b@h NOTICE anna :hi");
        Assert.Equal(2, replies.Count);
        Assert.StartsWith("ChanServ: ", replies[1]);
    });

    [Fact]
    public void QuakeNet_gets_Q_and_answers_from_Q_only() => UiThread.Run(async () =>
    {
        var (session, _, replies) = Make("irc.quakenet.org");
        Assert.All(session.ServicePages(), p => Assert.Equal("Q@CServe.quakenet.org", p.Target));
        await Receive(session, ":s 001 anna :Hi", ":Q!TheQBot@CServe.quakenet.org NOTICE anna :Done.", ":NickServ!x@y NOTICE anna :nein");
        Assert.Equal(["Q: Done."], replies);
    });

    [Fact]
    public void Other_networks_get_NickServ_and_ChanServ() =>
        Assert.Equal(["NickServ", "ChanServ"], Make().Session.ServicePages().Select(p => p.Service));

    [Fact]
    public void A_bouncer_login_is_neither_account_name_nor_password() => UiThread.Run(async () =>
    {
        Assert.False(Make(account: "anna/libera").Session.OwnsAccountPassword);
        Assert.Equal("anna", Make(account: "anna/libera").Session.ServiceAccount);
        Assert.Equal("konto", Make(account: "konto").Session.ServiceAccount);
        await Task.CompletedTask;
    });

    [Fact]
    public void Needs_a_connection() => UiThread.Run(async () =>
        await Assert.ThrowsAsync<IOException>(() => Make().Session.AskServiceAsync("NickServ", "STATUS", [])));
}

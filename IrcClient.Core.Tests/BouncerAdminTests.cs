using System.Text;
using System.Text.Json;

namespace IrcClient.Core.Tests;

public class BouncerAdminTests
{
    private const string Module = ":*modernirc!modernirc@modern-irc-bouncer PRIVMSG anna :";

    private static async Task<(IrcSession Session, List<string> Sent)> Attached(params string[] lines)
    {
        var sent = new List<string>();
        var session = new IrcSession(new("irc.test", 6697, true, "anna")) { Outgoing = line => { sent.Add(line); return Task.CompletedTask; } };
        await session.RegisterAsync();
        await Receive(session, [":modern-irc-bouncer CAP x ACK :server-time", ":s 001 anna :Hi", .. lines]);
        return (session, sent);
    }

    private static async Task Receive(IrcSession session, params string[] lines)
    {
        foreach (var line in lines) await session.HandleAsync(IrcMessage.Parse(line)!);
    }

    /// <summary>Setzt die JSON-Stücke der gesendeten Anfrage wieder zusammen.</summary>
    private static string Request(List<string> sent) => string.Concat(sent.Where(l => l.StartsWith("PRIVMSG *modernirc :ADMIN ", StringComparison.Ordinal))
        .Select(l => l["PRIVMSG *modernirc :".Length..].Split(' ', 4)[3]));

    [Fact]
    public void Reads_the_state_from_several_lines() => UiThread.Run(async () =>
    {
        var (session, sent) = await Attached(Module + "ADMIN ON 1");
        Assert.True(session.HasBouncerAdmin);
        var state = session.BouncerStateAsync();
        Assert.Equal("""{"op":"get"}""", Request(sent));

        await Receive(session,
            Module + """ADMIN 1 1 {"ok":true,"networks":[{"name":"libera","host":"irc.libera.chat","port":6697,"tls":true,"away":null,"hasAccountPassword":true,"channels":[{"name":"#a","joined":true,"hasKey":false}],"scripts":["a.js: l""",
            Module + """ADMIN 1 0 \u00e4uft"]}],"devices":[{"name":"laptop","added":"2026-12-27","current":true}]}""");

        var result = await state;
        var network = Assert.Single(result.Networks);
        Assert.Equal(("libera", 6697, true, null), (network.Name, network.Port, network.HasAccountPassword, network.Away));
        Assert.Equal("a.js: läuft", Assert.Single(network.Scripts));
        Assert.Equal("#a", Assert.Single(network.Channels).Name);
        Assert.True(Assert.Single(result.Devices).Current);
        // Nichts davon steht im Verlauf.
        Assert.DoesNotContain(session.Conversations.SelectMany(c => c.Lines), l => l.Text.Contains("ADMIN"));
    });

    [Fact]
    public void Splits_long_requests_into_ascii_lines() => UiThread.Run(async () =>
    {
        var (session, sent) = await Attached(Module + "ADMIN ON 1");
        var away = string.Concat(Enumerable.Repeat("Grüße 🙂 ", 120));
        var answer = session.AdminAsync(new() { ["op"] = "setNetwork", ["away"] = away });

        var lines = sent.Where(l => l.Contains(":ADMIN ", StringComparison.Ordinal)).ToList();
        Assert.True(lines.Count > 1);
        Assert.All(lines, l => Assert.True(Encoding.UTF8.GetByteCount(l) <= IrcConnection.MaxLineBytes && l.All(char.IsAscii)));
        Assert.All(lines.SkipLast(1), l => Assert.StartsWith("PRIVMSG *modernirc :ADMIN 1 1 ", l));
        Assert.StartsWith("PRIVMSG *modernirc :ADMIN 1 0 ", lines[^1]);
        Assert.Equal(away, JsonDocument.Parse(Request(sent)).RootElement.GetProperty("away").GetString());

        await Receive(session, Module + """ADMIN 1 0 {"ok":false,"error":"Dieses Netz gibt es nicht."}""");
        Assert.Equal("Dieses Netz gibt es nicht.", (await Assert.ThrowsAsync<IOException>(() => answer)).Message);
    });

    [Fact]
    public void Only_the_own_bouncer_can_be_administered() => UiThread.Run(async () =>
    {
        var sent = new List<string>();
        var session = new IrcSession(new("irc.test", 6697, true, "anna")) { Outgoing = line => { sent.Add(line); return Task.CompletedTask; } };
        await session.RegisterAsync();
        await Receive(session, ":irc.znc.in CAP x ACK :server-time", ":s 001 anna :Hi", ":*modernirc!modernirc@znc.in PRIVMSG anna :ADMIN ON 1");
        Assert.False(session.HasBouncerAdmin);
        await Assert.ThrowsAsync<IOException>(() => session.BouncerStateAsync());
    });

    [Theory]
    [InlineData("*bouncer")]
    [InlineData("*status")]
    public void Passwords_in_bouncer_commands_stay_hidden(string target) => UiThread.Run(async () =>
    {
        var (session, sent) = await Attached();
        // Ohne offenes Fenster, als Notice und dann im Gesprächsfenster.
        await session.ExecuteAsync(session.Status, $"/msg {target} set password geheim1");
        await session.ExecuteAsync(session.Status, $"/notice {target} set password geheim2");
        await session.ExecuteAsync(session.Status, $"/query {target} set password geheim3");
        var query = session.Conversations.Single(c => c.Name == target);
        await session.ExecuteAsync(query, "set serverpassword geheim4");
        await session.ExecuteAsync(session.Status, $"/msg {target} set password geheim5");
        // Manche Netze schicken Eigenes zurück.
        await Receive(session, $":anna!a@h PRIVMSG {target} :set password geheim6");

        Assert.Equal(5, sent.Count(l => l.Contains("password geheim", StringComparison.Ordinal)));
        Assert.DoesNotContain(session.Conversations.SelectMany(c => c.Lines), l => l.Text.Contains("geheim", StringComparison.Ordinal));
    });

    [Fact]
    public void A_script_may_be_longer_than_other_requests() => UiThread.Run(async () =>
    {
        var (session, sent) = await Attached(Module + "ADMIN ON 1");
        var text = new string('ä', 20_000);
        await Assert.ThrowsAsync<IOException>(() => session.AdminAsync(new() { ["op"] = "join", ["channel"] = text }));

        var saved = session.AdminAsync(new() { ["op"] = "writeScript", ["text"] = text });
        Assert.Equal(text, JsonDocument.Parse(Request(sent)).RootElement.GetProperty("text").GetString());
        await Receive(session, Module + """ADMIN 1 0 {"ok":true}""");
        await saved;
    });
}

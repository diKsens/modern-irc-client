using System.Net.Sockets;

namespace IrcClient.Core.Tests;

public class ProblemReportTests
{
    private static Exception Thrown(Exception error)
    {
        try { throw error; }
        catch (Exception ex) { return ex; }
    }

    [Fact]
    public void Errors_are_described_without_their_message()
    {
        var error = Thrown(new IOException(@"C:\Users\erik\geheim.txt", new SocketException((int)SocketError.ConnectionReset)));
        var text = ProblemLog.Describe(error);

        Assert.Contains("System.IO.IOException (0x", text);
        Assert.Contains("ConnectionReset", text);
        Assert.DoesNotContain("erik", text);
        Assert.DoesNotContain("geheim", text);
    }

    [Fact]
    public async Task Report_leaves_out_names_chats_passwords_and_private_hosts()
    {
        var session = new IrcSession(new IrcSessionOptions("bouncer.erik.example", 6697, true, "erik")
        {
            Channels = ["#privat"], Account = "erikkonto", AccountPassword = "hunter2", ServerPassword = "serverwort",
        }) { Outgoing = _ => Task.CompletedTask };
        foreach (var line in new[]
        {
            ":irc.test 001 erik :Willkommen erik!e@daheim.example",
            ":irc.test 004 erik bouncer.erik.example ircd-1.2 io ov",
            ":irc.test 005 erik NETWORK=ErikNetz :are supported",
            ":erik!e@daheim.example JOIN #privat",
            ":anna!a@h PRIVMSG #privat :streng vertraulich",
            ":irc.test 433 * erik :Nickname ist belegt",
        }) await session.HandleAsync(IrcMessage.Parse(line)!);

        var report = session.DescribeForReport() + string.Join('\n', ProblemLog.Entries);

        Assert.Contains("ircd-1.2", report);
        Assert.Contains("433", report);
        foreach (var secret in new[] { "erik", "Erik", "anna", "privat #", "#privat", "vertraulich", "hunter2", "serverwort", "daheim", "belegt" })
            Assert.DoesNotContain(secret, report);
    }

    [Fact]
    public async Task Report_names_well_known_networks()
    {
        var session = new IrcSession(new IrcSessionOptions("irc.libera.chat", 6697, true, "erik"));
        Assert.Contains("irc.libera.chat", session.DescribeForReport());
        await session.QuitAsync();
    }

    [Fact]
    public void Crash_is_kept_and_announced_once()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            Assert.False(ProblemLog.TakeNewCrash(folder));
            ProblemLog.Crash(folder, Thrown(new InvalidOperationException("hunter2")));

            Assert.True(ProblemLog.TakeNewCrash(folder));
            Assert.False(ProblemLog.TakeNewCrash(folder));
            var crash = ProblemLog.LastCrash(folder)!;
            Assert.Contains("InvalidOperationException", crash);
            Assert.DoesNotContain("hunter2", crash);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }
}

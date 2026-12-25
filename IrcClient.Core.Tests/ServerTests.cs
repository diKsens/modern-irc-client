namespace IrcClient.Core.Tests;

/// <summary>Läuft gegen einen echten IRC-Server, wenn IRC_TEST_SERVER gesetzt ist, z. B. "localhost:6667".</summary>
public class ServerTests
{
    [Fact]
    public void Two_clients_talk_through_a_real_server()
    {
        if (Environment.GetEnvironmentVariable("IRC_TEST_SERVER")?.Split(':') is not [var host, var port]) return;

        UiThread.Run(async () =>
        {
            var channel = $"#test{Random.Shared.Next(10000)}";
            IrcSession Start(string nick)
            {
                var session = new IrcSession(new(host, int.Parse(port), false, nick) { Channels = [channel], AccountPassword = "geheim", Rules = [ConnectRule.NickServ] });
                _ = session.RunAsync();
                return session;
            }
            static Conversation? Channel(IrcSession s) => s.Conversations.FirstOrDefault(c => c.Kind == ConversationKind.Channel);

            var anna = Start("anna");
            await UiThread.Until(() => Channel(anna)?.Users.Count == 1);
            var bob = Start("bob");
            await UiThread.Until(() => Channel(bob)?.Users.Count == 2 && Channel(anna)!.Users.Count == 2);
            Assert.Equal(["@anna", "bob"], Channel(bob)!.Users.Select(u => u.DisplayName));

            await anna.ExecuteAsync(Channel(anna)!, "Grüße 👋");
            await UiThread.Until(() => Channel(bob)!.Lines.Any(l => l is { Nick: "anna", Text: "Grüße 👋" }));
            await anna.ExecuteAsync(Channel(anna)!, "/topic Thema");
            await UiThread.Until(() => Channel(bob)!.Topic == "Thema");
            await anna.ExecuteAsync(Channel(anna)!, "/op bob");
            await UiThread.Until(() => Channel(anna)!.Users.All(u => u.Symbol == "@"));
            await bob.ExecuteAsync(bob.Status, "/list");
            await UiThread.Until(() => bob.ChannelList.Any(e => e.Name == channel && e.Users == 2));
            await bob.ExecuteAsync(bob.Status, "/nick robert");
            await UiThread.Until(() => Channel(anna)!.Users.Any(u => u.Nick == "robert"));

            await bob.QuitAsync();
            await UiThread.Until(() => Channel(anna)!.Users.Count == 1);
            await anna.QuitAsync();
            await UiThread.Until(() => anna.State == SessionState.Disconnected);
        });
    }
}

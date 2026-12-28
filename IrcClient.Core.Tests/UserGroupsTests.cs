using System.Collections.ObjectModel;

namespace IrcClient.Core.Tests;

public class UserGroupsTests
{
    private static ChannelUser User(string nick, string modes = "") => new(nick, modes, "");

    private static string Show(UserGroups groups) => string.Join(" ", groups.Select(g => g switch { UserHeading h => $"[{h.Count}]", ChannelUser u => u.Nick, _ => "?" }));

    [Fact]
    public void Groups_follow_every_change()
    {
        var users = new ObservableCollection<ChannelUser> { User("anna", "o"), User("ben", "v"), User("cara") };
        using var groups = new UserGroups(users);
        Assert.Equal("[1] anna [1] ben [1] cara", Show(groups));

        users.Insert(3, User("dora"));
        users.Insert(0, User("adam", "q"));
        Assert.Equal("[2] adam anna [1] ben [2] cara dora", Show(groups));

        users.RemoveAt(2); // ben, die Voice-Gruppe verschwindet
        Assert.Equal("[2] adam anna [2] cara dora", Show(groups));

        users.Insert(2, User("eva", "v"));
        users[4] = User("dora") with { IsAway = true };
        Assert.Equal("[2] adam anna [1] eva [2] cara dora", Show(groups));
        Assert.True(groups.OfType<ChannelUser>().Last().IsAway);

        users[2] = User("eva"); // Gruppenwechsel an Ort und Stelle
        Assert.Equal("[2] adam anna [3] eva cara dora", Show(groups));

        users.Clear();
        Assert.Empty(groups);
    }
}

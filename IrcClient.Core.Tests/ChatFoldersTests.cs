using System.Text.Json;

namespace IrcClient.Core.Tests;

public sealed class ChatFoldersTests
{
    private static ChatRef Ref(string name, string host = "irc.a.example") => ChatRef.Of(host, 6697, name);

    private sealed record Chat(string Label, ChatRef? Key);

    private static string Show(ChatFolders folders, params Chat[] chats) => string.Join(" | ", folders.Arrange(chats, c => c.Key)
        .Select(s => $"{s.Folder?.Name ?? s.Kind.ToString()}: {string.Join(' ', s.Chats.Select(c => c.Label))}".TrimEnd()));

    [Fact]
    public void Chats_of_several_networks_appear_once_in_the_order_of_the_lists()
    {
        var folders = new ChatFolders();
        var work = folders.Add("Arbeit")!;
        folders.Put(Ref("#b", "irc.b.example"), work);
        folders.Put(Ref("#a"), work);
        folders.TogglePin(Ref("#a"));
        folders.Add("Leer");
        Chat[] chats = [new("status", null), new("a", Ref("#a")), new("x", Ref("#x")), new("b", Ref("#b", "IRC.B.example"))];

        Assert.Equal("Pinned: a | Arbeit: b | Leer: | Rest: status x", Show(folders, chats));

        folders.TogglePin(Ref("#a")); // Zurück an den alten Platz.
        Assert.Equal("Arbeit: b a | Leer: | Rest: status x", Show(folders, chats));
    }

    [Fact]
    public void The_same_channel_name_on_another_network_is_another_chat()
    {
        var folders = new ChatFolders();
        folders.TogglePin(Ref("#test"));

        Assert.Equal("Pinned: a | Rest: b", Show(folders, new Chat("b", Ref("#test", "irc.b.example")), new Chat("a", Ref("#test"))));
    }

    [Fact]
    public void A_chat_is_in_one_folder_at_most_and_closed_chats_keep_their_place()
    {
        var folders = new ChatFolders();
        var (one, two) = (folders.Add("Eins")!, folders.Add("Zwei")!);
        folders.Put(Ref("#a"), one);
        folders.Put(Ref("#a"), two);

        Assert.Empty(one.Chats);
        Assert.Same(two, folders.FolderOf(Ref("#a")));
        Assert.Equal("Eins: | Zwei: | Rest:", Show(folders));
        Assert.Single(two.Chats);

        folders.Put(Ref("#a"), null);
        Assert.Null(folders.FolderOf(Ref("#a")));
    }

    [Fact]
    public void Moving_skips_closed_chats()
    {
        List<ChatRef> list = [Ref("#a"), Ref("#zu"), Ref("#b")];

        ChatFolders.Move(list, Ref("#b"), -1, c => c.Name != "#zu");

        Assert.Equal(["#b", "#zu", "#a"], list.Select(c => c.Name));
        ChatFolders.Move(list, Ref("#b"), -1, _ => true); // Schon ganz oben.
        Assert.Equal("#b", list[0].Name);
    }

    [Fact]
    public void Folders_can_be_sorted_renamed_and_moved()
    {
        var folders = new ChatFolders();
        var games = folders.Add("  Spiele ")!;
        var work = folders.Add("Arbeit")!;

        Assert.Same(games, folders.Add("spiele"));
        Assert.Null(folders.Add(" \n "));
        Assert.False(folders.Rename(work, "Spiele"));
        Assert.True(folders.Rename(games, "spiele"));
        Assert.Equal(ChatFolders.MaxNameLength, folders.Add(new string('x', 100))!.Name.Length);

        folders.Move(work, -1);
        Assert.Equal("Arbeit", folders.Folders[0].Name);

        List<ChatRef> list = [Ref("#zebra"), Ref("anna"), Ref("&mitte")];
        ChatFolders.SortByName(list);
        Assert.Equal(["anna", "&mitte", "#zebra"], list.Select(c => c.Name));
    }

    [Fact]
    public void A_new_nick_takes_over_pin_and_folder()
    {
        var folders = new ChatFolders();
        var folder = folders.Add("Freunde")!;
        folders.TogglePin(Ref("anna"));
        folders.Put(Ref("anna"), folder);

        Assert.True(folders.Renamed(Ref("anna"), Ref("anna_weg")));

        Assert.Equal(Ref("anna_weg"), Assert.Single(folders.Pinned));
        Assert.Equal(Ref("anna_weg"), Assert.Single(folder.Chats));
        Assert.False(folders.Renamed(Ref("niemand"), Ref("jemand")));
    }

    [Fact]
    public void Folders_survive_saving_as_JSON()
    {
        var folders = new ChatFolders { Enabled = true };
        folders.Put(Ref("#a"), folders.Add("Arbeit"));
        folders.TogglePin(Ref("#b"));

        var loaded = JsonSerializer.Deserialize<ChatFolders>(JsonSerializer.Serialize(folders))!;

        Assert.True(loaded.Enabled);
        Assert.Equal(Ref("#a"), Assert.Single(Assert.Single(loaded.Folders).Chats));
        Assert.True(loaded.IsPinned(Ref("#b")));
    }
}

namespace IrcClient.Core.Tests;

public sealed class KeyBindingsTests
{
    private static KeyChord Chord(string text) => KeyChord.Parse(text)!;

    [Theory]
    [InlineData("Ctrl+K")]
    [InlineData("Alt+Shift+Up")]
    [InlineData("F5")]
    [InlineData("Ctrl+188")]
    public void A_chord_survives_saving(string text) => Assert.Equal(text, Chord(text).ToString());

    [Theory]
    [InlineData("")]
    [InlineData("Ctrl+")]
    [InlineData("Win+K")]
    public void Nonsense_is_no_chord(string text) => Assert.Null(KeyChord.Parse(text));

    [Theory]
    [InlineData("Ctrl+Shift+M", true)]
    [InlineData("Alt+Left", true)]
    [InlineData("F2", true)]
    [InlineData("Shift+F12", true)]
    [InlineData("F", false)]
    [InlineData("Shift+A", false)]
    [InlineData("Ctrl+Alt+Q", false)] // AltGr+Q ist auf deutschen Tastaturen das @.
    [InlineData("Ctrl+V", false)]
    [InlineData("Ctrl+Left", false)]
    [InlineData("Ctrl+Enter", false)]
    [InlineData("Alt+F4", false)]
    public void Keys_needed_for_typing_stay_free(string text, bool allowed) => Assert.Equal(allowed, Chord(text).Problem() is null);

    [Fact]
    public void Every_default_is_allowed_and_unique()
    {
        var defaults = KeyBindings.Actions.Where(a => a.DefaultKeys.Length > 0).Select(a => a.DefaultKeys).ToList();
        Assert.All(defaults, d => Assert.Null(Chord(d).Problem()));
        Assert.Equal(defaults.Count, defaults.Distinct().Count());
        Assert.Equal(KeyBindings.Actions.Count, KeyBindings.Actions.Select(a => a.Id).Distinct().Count());
    }

    [Fact]
    public void Assigning_a_used_chord_moves_it_and_only_changes_are_stored()
    {
        var keys = new KeyBindings();

        var lost = keys.Assign(KeyBindings.Inbox, Chord("Ctrl+K"));

        Assert.Single(lost);
        Assert.Null(keys.Chord(KeyBindings.Jump));
        Assert.Equal(KeyBindings.Inbox, keys.FindAction(Chord("Ctrl+K"))!.Id);
        Assert.Equal(2, keys.Overrides.Count);

        keys.Reset(KeyBindings.Jump);

        Assert.Equal(Chord("Ctrl+K"), keys.Chord(KeyBindings.Jump));
        Assert.Null(keys.Chord(KeyBindings.Inbox));
        Assert.DoesNotContain(KeyBindings.Jump, keys.Overrides.Keys);
    }

    [Fact]
    public void Commands_and_actions_never_share_a_chord()
    {
        var keys = new KeyBindings();
        var command = keys.AddCommand();
        command.Command = "join #linux";

        Assert.Single(keys.Assign(command, Chord("Ctrl+B")));
        Assert.Null(keys.FindAction(Chord("Ctrl+B")));
        Assert.Equal("join #linux", keys.FindCommand(Chord("Ctrl+B")));

        Assert.Equal(["/join #linux"], keys.Assign(KeyBindings.Italic, Chord("Ctrl+B")));
        Assert.Null(keys.FindCommand(Chord("Ctrl+B")));
    }

    [Fact]
    public void Resetting_everything_keeps_own_commands_in_front()
    {
        var keys = new KeyBindings(commands: [new() { Keys = "Ctrl+F", Command = "/away" }]);

        keys.ResetAll();

        Assert.Null(keys.Chord(KeyBindings.History));
        Assert.Equal("/away", keys.FindCommand(Chord("Ctrl+F")));
    }

    [Theory]
    [InlineData("/join #a", "/join #a")]
    [InlineData(" join #a ", "/join #a")]
    [InlineData("//hallo", "/hallo")]
    [InlineData("", "")]
    public void A_shortcut_never_sends_chat_text(string typed, string stored) => Assert.Equal(stored, CommandShortcut.Normalize(typed));
}

namespace IrcClient.Core.Tests;

public class InputHistoryTests
{
    [Fact]
    public void Tab_cycles_through_matches()
    {
        var history = new InputHistory();
        string[] nicks = ["anna", "bob", "Andi"];
        var first = history.Complete("an", 2, nicks, []);
        Assert.Equal(("anna: ", 6), first);
        Assert.Equal(("Andi: ", 6), history.Complete(first.Text, first.Caret, nicks, []));
        history.ResetCompletion();
        Assert.Equal(("hi bob !", 7), history.Complete("hi bo!", 5, nicks, []));
        history.ResetCompletion();
        Assert.Equal(("#test ", 6), history.Complete("#t", 2, nicks, ["#test"]));
    }

    [Fact]
    public void Arrow_keys_keep_the_draft()
    {
        var history = new InputHistory();
        history.Add("eins");
        history.Add("zwei");
        Assert.Equal("zwei", history.Previous("entwurf"));
        Assert.Equal("eins", history.Previous("zwei"));
        Assert.Equal("eins", history.Previous("eins"));
        Assert.Equal("zwei", history.Next());
        Assert.Equal("entwurf", history.Next());
    }
}

namespace IrcClient.Core.Tests;

public class ScriptTests
{
    [Fact]
    public void Example_is_valid()
    {
        var script = Script.Parse(Script.Example);
        Assert.Empty(script.Errors);
        Assert.NotNull(script.FindAlias("f2"));
        Assert.Equal("Begrüßen", script.MenuItems.Single().Title);
    }

    [Theory]
    [InlineData("alias x {\n me a", 1)]
    [InlineData("\nfoo bar", 2)]
    [InlineData("alias x { $1- }", 1)]
    [InlineData("on *:TEXT:*:#:{ $1- }", 1)]
    [InlineData("on *:GIBTSNICHT:*:{ me a }", 1)]
    [InlineData("menu irgendwo {\n a:me b\n}", 1)]
    [InlineData("alias x { if ($1) { me a } }", 1)]
    public void Errors_name_the_line(string source, int line) => Assert.Equal(line, Script.Parse(source).Errors[0].Line);

    [Fact]
    public void Expands_placeholders_once()
    {
        var context = new ScriptContext("ich", "Netz", "#c", "bob", "eins $nick drei");
        Assert.Equal("say $nick drei bob ich #c Netz $unbekannt", Script.Expand("say $2- $nick $me $chan $network $unbekannt", context));
        Assert.Equal("say ", Script.Expand("say $9", context));
        Assert.Throws<ArgumentException>(() => Script.Expand("say $$9", context));
        Assert.InRange(int.Parse(Script.Expand("$rand(3,5)", context)), 3, 5);
    }
}

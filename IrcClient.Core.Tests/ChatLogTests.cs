namespace IrcClient.Core.Tests;

public class ChatLogTests
{
    [Fact]
    public async Task Writes_plain_text_per_window_and_day()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var line = new ChatLine(LineKind.Message, "bob", "\x02" + "fett\x02 grüße");
            await using (var log = new ChatLog(root))
            {
                log.Write("Libera", "#Test", line);
                log.Write("Libera", "#test", new ChatLine(LineKind.Action, "bob", "winkt"));
            }
            var text = await File.ReadAllLinesAsync(Path.Combine(root, "libera", "#test", $"{line.Time:yyyy-MM-dd}.log"));
            Assert.Equal(["<bob> fett grüße", "* bob winkt"], text.Select(t => t[11..]));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Theory]
    [InlineData("..")]
    [InlineData("#../../etc")]
    [InlineData("a\\b|c")]
    [InlineData("con")]
    [InlineData("")]
    public void Names_stay_inside_the_log_folder(string name)
    {
        var safe = ChatLog.SafeName(name);
        Assert.NotEmpty(safe);
        Assert.DoesNotContain(safe, c => c is '/' or '\\' or '|');
        Assert.NotEqual("con", safe);
        var root = Path.GetFullPath("logs");
        Assert.Equal(root, Path.GetDirectoryName(Path.GetFullPath(Path.Combine(root, safe))));
    }
}

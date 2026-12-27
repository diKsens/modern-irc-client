using System.Text;
using System.Text.Json;

namespace IrcClient.Core.Tests;

public class SettingsSyncTests
{
    private static Task<byte[]> Answer(object items) => Task.FromResult(JsonSerializer.SerializeToUtf8Bytes(items));

    [Fact]
    public async Task Takes_the_bouncers_state_and_keeps_a_backup()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        var bookmarks = Path.Combine(folder, "lesezeichen.json");
        File.WriteAllText(bookmarks, "[]");
        var sync = new SettingsSync(folder);

        var changed = await sync.RunAsync(new Dictionary<string, byte[]> { ["ordner"] = [1] }, _ => Answer(new Dictionary<string, object>
        {
            ["lesezeichen.json"] = new { Version = 3, Data = Encoding.UTF8.GetBytes("[1]") },
            ["themes/a.json"] = new { Version = 1, Data = new byte[] { 7 } },
            ["themes/../../boese.json"] = new { Version = 1, Data = new byte[] { 7 } },
            ["ordner"] = new { Version = 1, Data = (byte[]?)null },
        }));

        Assert.Equal(["lesezeichen.json", "themes/a.json"], changed.Keys.Order());
        Assert.Equal("[1]", File.ReadAllText(bookmarks));
        Assert.Single(Directory.GetFiles(Path.Combine(folder, "sicherungen")));
        Assert.False(File.Exists(Path.Combine(folder, "..", "boese.json")));

        // Unverändertes wird beim nächsten Mal nicht mehr mitgeschickt.
        var sent = "";
        await sync.RunAsync(new Dictionary<string, byte[]> { ["ordner"] = [1] }, request =>
        {
            sent = Encoding.UTF8.GetString(request);
            return Answer(new Dictionary<string, object>());
        });
        Assert.DoesNotContain("\"Data\":\"", sent);
        Directory.Delete(folder, true);
    }
}

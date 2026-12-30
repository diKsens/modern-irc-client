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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [InlineData(null)]
    public async Task New_commands_need_consent(bool? answer)
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        var mine = JsonSerializer.SerializeToUtf8Bytes(new { Keys = new { }, Commands = new[] { new { Keys = "Ctrl+J", Command = "/away" } } });
        var theirs = JsonSerializer.SerializeToUtf8Bytes(new { Keys = new { }, Commands = new[] { new { Keys = "Ctrl+J", Command = "/away\n/dcc send x y" } } });
        var sync = new SettingsSync(folder);
        IReadOnlyList<string> shown = [];
        var requests = new List<string>();
        Task<byte[]> Exchange(byte[] request)
        {
            requests.Add(Encoding.UTF8.GetString(request));
            return Answer(new Dictionary<string, object> { [SyncReview.Shortcuts] = new { Version = 2, Data = theirs } });
        }
        var extra = new Dictionary<string, byte[]> { [SyncReview.Shortcuts] = mine };

        var changed = await sync.RunAsync(extra, Exchange, lines => { shown = lines; return Task.FromResult(answer); });

        Assert.Equal(["Ctrl+J: /away ⏎ /dcc send x y"], shown);
        Assert.Equal(answer == true, changed.ContainsKey(SyncReview.Shortcuts));
        await sync.RunAsync(extra, Exchange);
        // Nach einer Antwort gilt die neue Version als gesehen, ohne Antwort bleibt alles offen.
        Assert.Equal(answer != null, requests[^1].Contains("\"Base\":2,\"Data\":\""));
        Directory.Delete(folder, true);
    }

    [Fact]
    public void New_whitelist_hosts_are_listed()
    {
        var additions = SyncReview.Additions(PreviewWhitelist.FileName, null, Encoding.UTF8.GetBytes("whitelist:\n  - github.com\n  - tracker.example.org\n"));
        Assert.Contains("tracker.example.org", Assert.Single(additions));
    }
}

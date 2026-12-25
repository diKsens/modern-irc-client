using IrcClient.Scripting;

namespace IrcClient.Core.Tests;

public class SystemInfoScriptTests
{
    // Ersetzt Programme und Dateien durch feste Werte, damit die Zeile auf jedem Rechner gleich ist.
    private const string Windows = """

        WINDOWS = True
        def run(program, arguments, seconds):
            return "\n".join(["os|Microsoft Windows 11 Pro", "uptime|273600", "ram|33554432|18664652",
                "cpu|AMD Ryzen 7 5800X 8-Core Processor|8|16", "load|12", "gpu|NVIDIA GeForce RTX 3070",
                "gpu|Intel(R) UHD Graphics 770", "vram|Intel(R) UHD Graphics 770|2147483648", "nvidia|NVIDIA GeForce RTX 3070|8192|5|54"])
        """;

    private const string Linux = """

        WINDOWS = False
        time.sleep = lambda s: None
        FILES = {
            "/proc/stat": "cpu  100 0 100 800 0 0 0 0\n",
            "/proc/cpuinfo": "processor : 0\nmodel name : Intel(R) Core(TM) i5-8250U CPU @ 1.60GHz\nphysical id : 0\ncore id : 0\nprocessor : 1\nphysical id : 0\ncore id : 0\n",
            "/proc/meminfo": "MemTotal: 16777216 kB\nMemAvailable: 8388608 kB\n",
            "/proc/uptime": "3900.5 100.0\n",
            "/etc/os-release": 'PRETTY_NAME="Ubuntu 24.04 LTS"\n',
            "/d/vendor": "0x1002\n", "/d/uevent": "PCI_SLOT_NAME=0000:03:00.0\n",
            "/d/mem_info_vram_total": "17163091968\n", "/d/gpu_busy_percent": "3\n", "/d/t": "45000\n",
        }
        read = lambda path: FILES.get(path, "")
        find = lambda pattern: ["/d"] if "drm" in pattern else ["/d/t"]
        run = lambda program, arguments, seconds: "03:00.0 VGA compatible controller: Advanced Micro Devices, Inc. [AMD/ATI] Navi 21 [Radeon RX 6800] (rev c1)\n" if program == "lspci" else ""
        """;

    private static void Run(string fakes, Func<IrcSession, Conversation, List<string>, ScriptManager, Task> test) => UiThread.Run(async () =>
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        await File.WriteAllTextAsync(Path.Combine(folder, "systeminfo.py"), ScriptManager.SystemInfo.Template + fakes);
        var sent = new List<string>();
        var session = new IrcSession(new("irc.test", 6697, true, "erik")) { Outgoing = line => { sent.Add(line); return Task.CompletedTask; } };
        foreach (var line in new[] { ":s 001 erik :Hi", ":erik!d@h JOIN #c" })
            await session.HandleAsync(IrcMessage.Parse(line)!);
        var channel = session.Conversations[1];
        sent.Clear();

        using var manager = new ScriptManager(folder, SynchronizationContext.Current!, () => channel);
        manager.Attach(session);
        manager.Load([]);
        for (var i = 0; i < 300 && !await session.ExecuteAsync(channel, "/sys cpu nix"); i++) await Task.Delay(100);
        await test(session, channel, sent, manager);
        Directory.Delete(folder, true);
    });

    private static async Task<string> Send(IrcSession session, Conversation channel, List<string> sent, ScriptManager manager, string command)
    {
        sent.Clear();
        await session.ExecuteAsync(channel, command);
        await UiThread.Until(() => sent.Count == 1 || manager.ErrorOf("systeminfo.py") is not null);
        Assert.True(manager.ErrorOf("systeminfo.py") is null, manager.ErrorOf("systeminfo.py"));
        return sent[0];
    }

    [Fact]
    public void Windows_values_become_one_line() => Run(Windows, async (session, channel, sent, manager) =>
    {
        var line = await Send(session, channel, sent, manager, "/sys");
        Assert.Equal("PRIVMSG #c :CPU: Ryzen 7 5800X (8C/16T, 12 %) · RAM: 14,2/32 GB (44 %) · " +
            "GPU: RTX 3070 (8 GB, 5 %, 54 °C) + UHD Graphics 770 (2 GB) · OS: Windows 11 Pro · Uptime: 3 T 4 h", line);
        Assert.Equal("PRIVMSG #c :RAM: 14,2/32 GB (44 %)", await Send(session, channel, sent, manager, "/sys ram"));
    });

    [Fact]
    public void Linux_values_become_one_line() => Run(Linux, async (session, channel, sent, manager) =>
    {
        var line = await Send(session, channel, sent, manager, "/sys gpu cpu ram os uptime");
        Assert.StartsWith("PRIVMSG #c :CPU: i5-8250U (1C/2T", line);
        Assert.EndsWith("RAM: 8/16 GB (50 %) · GPU: Radeon RX 6800 (16 GB, 3 %, 45 °C) · OS: Ubuntu 24.04 LTS · Uptime: 1 h 5 min", line);
    });

    [Fact]
    public void Test_mode_sends_nothing() => Run(Linux, async (session, channel, sent, manager) =>
    {
        sent.Clear();
        await session.ExecuteAsync(channel, "/sys test ram");
        await UiThread.Until(() => channel.Lines.Any(l => l.Text.Contains("RAM: 8/16 GB")));
        Assert.Empty(sent);
    });
}

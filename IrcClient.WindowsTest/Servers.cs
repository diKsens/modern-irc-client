using System.Diagnostics;
using System.Text.Json;

namespace IrcClient.WindowsTest;

/// <summary>Ergo und der Bouncer, beide nur auf diesem Rechner. Gebaut werden sie von setup.ps1.</summary>
internal sealed class Servers : IDisposable
{
    public const int Plain = 6667, Tls = 6698, BouncerPort = 6697;

    private readonly List<Process> _processes = [];
    private readonly string _bouncer, _config;

    public Servers(string built, string work, string logs)
    {
        Directory.CreateDirectory(work);
        Directory.CreateDirectory(logs);
        foreach (var file in new[] { "fullchain.pem", "privkey.pem" }) File.Copy(Path.Combine(built, file), Path.Combine(work, file), true);

        var ergo = Path.Combine(built, "ergo.exe");
        var yaml = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ergo.yaml")).Replace("\r\n", "\n")
            .Replace($"        \"127.0.0.1:{Plain}\":\n", $"        \"127.0.0.1:{Plain}\":\n        \"127.0.0.1:{Tls}\":\n            tls:\n                cert: fullchain.pem\n                key: privkey.pem\n");
        File.WriteAllText(Path.Combine(work, "ergo.yaml"), yaml);
        Run(ergo, work, "initdb", "--conf", "ergo.yaml");
        Start(ergo, work, Path.Combine(logs, "ergo.log"), "run", "--conf", "ergo.yaml");
        Listening(Plain);

        _bouncer = Path.Combine(built, "bouncer", "modern-irc-bouncer.exe");
        _config = Path.Combine(work, "data", "bouncer.json");
        Directory.CreateDirectory(Path.GetDirectoryName(_config)!);
        File.WriteAllText(_config, JsonSerializer.Serialize(new
        {
            listen = new { address = "127.0.0.1", port = BouncerPort, certificate = Path.Combine(work, "fullchain.pem"), key = Path.Combine(work, "privkey.pem") },
            users = new[]
            {
                new
                {
                    name = "tester", passwordHash = "",
                    networks = new[] { new { name = "testnetz", host = "127.0.0.1", port = Plain, tls = false, nick = "Bouncy", channels = new[] { "#bouncer" } } },
                },
            },
        }));
        Start(_bouncer, work, Path.Combine(logs, "bouncer.log"), _config);
        Listening(BouncerPort);
    }

    /// <summary>Ein Einmal-Code zum Koppeln, wie mit der Kommandozeile des Bouncers.</summary>
    public string PairingCode() => Run(_bouncer, Path.GetDirectoryName(_config)!, "pair", _config, "tester").Trim().Split('\n')[^1].Trim();

    private static void Listening(int port) => Wait.Until($"Port {port} ist offen", () =>
    {
        try
        {
            using var probe = new System.Net.Sockets.TcpClient("127.0.0.1", port);
            return true;
        }
        catch (System.Net.Sockets.SocketException) { return false; }
    }, 30);

    private static string Run(string program, string folder, params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(program, arguments) { WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true })!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidOperationException($"{Path.GetFileName(program)} {arguments[0]}: {error.Result} {output}");
        return output;
    }

    private void Start(string program, string folder, string log, params string[] arguments)
    {
        var process = new Process { StartInfo = new(program, arguments) { WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true } };
        var writer = TextWriter.Synchronized(new StreamWriter(log) { AutoFlush = true });
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) writer.WriteLine(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) writer.WriteLine(e.Data); };
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        _processes.Add(process);
    }

    public void Dispose()
    {
        foreach (var process in _processes)
        {
            if (!process.HasExited) process.Kill(true);
        }
    }
}

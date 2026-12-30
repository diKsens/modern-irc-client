using System.Net;
using System.Net.Sockets;
using System.Text;
using FlaUI.Core.Definitions;
using FlaUI.Core.WindowsAPI;

namespace IrcClient.WindowsTest;

/// <summary>Die Punkte der Checkliste, die ohne echtes Netz und zweites Gerät gehen, in einer festen Reihenfolge.</summary>
internal sealed class Scenario(App app, Servers servers, string data, string output) : IDisposable
{
    private const string Nick = "Tester";
    private readonly List<(string Number, string Title, string? Problem)> _results = [];
    private Bot? _mara;
    private Bot Mara => _mara ?? throw new InvalidOperationException("Die Gegenseite ist nicht verbunden.");

    public void Dispose() => _mara?.Dispose();

    public int Run()
    {
        Step("V2", "Erster Start zeigt die Begrüßung", () =>
        {
            app.Start();
            app.Find("PrimaryButton", ControlType.Button);
            app.Close();
        });

        // Ab hier auf Deutsch, so wie in der Checkliste.
        Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(data, "settings.json"), """{ "Language": "de", "AutoUpdate": false }""");
        _mara = new Bot("Mara", Servers.Plain);
        Mara.Send("JOIN #test");
        Mara.Expect(" 366 Mara #test ");

        Step("2", "Mit TLS verbinden, Channel betreten, schreiben und empfangen", () =>
        {
            app.Start();
            AddNetwork("Testnetz", Servers.Tls, "#test");
            app.Sees("#test");
            app.Send("Hallo aus dem Test");
            Mara.Expect("PRIVMSG #test :Hallo aus dem Test");
            Mara.Say("#test", "Antwort an den Test");
            app.Sees("Antwort an den Test");
            Mara.Say(Nick, "Eine private Nachricht");
            app.Click("Mara", ControlType.Button);
            app.Sees("Eine private Nachricht");
        });

        Step("R2", "Ungesendeter Text bleibt beim ersten Chat", () =>
        {
            app.Click("#test", ControlType.Button);
            app.Type("InputBox", "nur ein Entwurf");
            app.Click("Mara", ControlType.Button);
            Require(!Input().Contains("Entwurf"), "Der Entwurf ist in den nächsten Chat gewandert.");
            app.Click("#test", ControlType.Button);
            Require(Input().Contains("nur ein Entwurf"), "Der Entwurf ist verloren.");
            app.Type("InputBox", "");
        });

        Step("4", "Eine Erwähnung steht im Posteingang", () =>
        {
            app.Click("Mara", ControlType.Button);
            Mara.Say("#test", $"{Nick}: schau mal in den Posteingang");
            Thread.Sleep(1000);
            app.Click("Posteingang und Lesezeichen");
            app.Sees("schau mal in den Posteingang");
            app.Press(VirtualKeyShort.ESCAPE);
        });

        Step("18", "Auf eine Nachricht reagieren", () =>
        {
            app.Click("#test", ControlType.Button);
            Mara.Say("#test", "Darauf bitte reagieren");
            app.Sees("Darauf bitte reagieren");
            Hover("Darauf bitte reagieren");
            app.Click("Reagieren");
            app.Click("Daumen hoch");
            Mara.Expect("👍");
        });

        Step("17", "Auf eine Nachricht antworten", () =>
        {
            Mara.Say("#test", "Darauf bitte antworten");
            app.Sees("Darauf bitte antworten");
            Hover("Darauf bitte antworten");
            app.Click("Antworten", ControlType.Button);
            app.Send("die Antwort");
            var line = Mara.Expect("die Antwort");
            Require(line.Contains("reply=") || line.Contains("Darauf bitte antworten"), "Die Antwort sagt nicht, worauf sie sich bezieht: " + line);
        });

        Step("5", "Eine Datei per DCC empfangen", ReceiveFile);

        Step("7/8", "Client-Zertifikat: Der Fingerabdruck bleibt gleich", () =>
        {
            app.Click("Netze und Server");
            app.Click("Testnetz", ControlType.Text);
            app.Click("CertificateBox");
            var first = Value("FingerprintBox");
            Require(first.Length >= 64, "Kein Fingerabdruck: " + first);
            app.Click("SecondaryButton");
            app.Click("Netze und Server");
            app.Click("Testnetz", ControlType.Text);
            Require(Value("FingerprintBox") == first, "Nach dem Speichern ist der Fingerabdruck ein anderer.");
            app.Click("CertificateBox");
            app.Click("SecondaryButton");
        });

        Step("N10", "Bei NickServ über das Fenster anmelden, das Passwort bleibt unsichtbar", LogIn);

        Step("9", "Koppeln mit falschem Code gibt eine verständliche Meldung", () =>
        {
            app.Click("Netze und Server");
            app.Click("Mit Bouncer koppeln");
            app.Type("PairHostBox", "localhost");
            app.Type("PairPortBox", Servers.BouncerPort.ToString());
            app.Type("PairCodeBox", "test");
            app.Click("PairButton");
            app.Sees("Der Code ist falsch oder abgelaufen.");
            app.Press(VirtualKeyShort.ESCAPE);
            app.Click("CloseButton", ControlType.Button);
        });

        Step("10", "Der Fehlerbericht nennt keine Chats, Nicks oder Channels", () =>
        {
            app.Click("Einstellungen");
            app.Click("Programm", ControlType.Text);
            app.Click("Fehlerbericht …");
            app.Sees("IRCv3");
            var report = ReportText();
            foreach (var secret in new[] { Nick, "Mara", "#test", "Darauf", "127.0.0.1" })
                Require(!report.Contains(secret, StringComparison.Ordinal), $"Im Bericht steht „{secret}“.");
            app.Click("CloseButton", ControlType.Button);
        });

        Step("N13", "Die großen Fenster gehen auf und wieder zu", () =>
        {
            foreach (var button in new[] { "Einstellungen", "Netze und Server", "Skripte" })
            {
                app.Click(button);
                app.Find("CloseButton", ControlType.Button);
                app.Snapshot(output, "fenster-" + button.Replace(' ', '-'));
                app.Click("CloseButton", ControlType.Button);
                app.Gone("CloseButton", ControlType.Button);
            }
        });

        Step("B1", "Mit dem Bouncer koppeln, sein Netz verbindet ohne Passwort", () =>
        {
            var code = servers.PairingCode();
            app.Click("Netze und Server");
            app.Click("Mit Bouncer koppeln");
            app.Type("PairHostBox", "localhost");
            app.Type("PairPortBox", Servers.BouncerPort.ToString());
            app.Type("PairCodeBox", code);
            app.Click("PairButton");
            app.Click("testnetz (localhost)", ControlType.Text);
            app.Click("PrimaryButton");
            app.Find("#bouncer", ControlType.Button, 40);
        });

        Step("B2/B3", "Nach dem Neustart ist Verpasstes da, der Topic-Wechsel steht im Posteingang", () =>
        {
            app.Click("Netze und Server");
            app.Click("testnetz (localhost)", ControlType.Text);
            app.Click("AutoConnectBox");
            app.Click("SecondaryButton");
            app.Close();
            Mara.Send("JOIN #bouncer");
            Mara.Expect(" 366 Mara #bouncer ");
            Mara.Say("#bouncer", "Das hast du verpasst");
            Mara.Send("TOPIC #bouncer :Neues Topic in deiner Abwesenheit");
            app.Start();
            app.Find("#bouncer", ControlType.Button, 40);
            app.Click("#bouncer", ControlType.Button);
            app.Sees("Das hast du verpasst", 40);
            app.Click("Posteingang und Lesezeichen");
            app.Sees("Neues Topic in deiner Abwesenheit");
            app.Press(VirtualKeyShort.ESCAPE);
        });

        Step("N4", "„Bouncer verwalten“ zeigt Netze, Geräte, Dateien und Skripte", () =>
        {
            app.RightClick(app.Find("testnetz (localhost)", ControlType.Button));
            app.Click("Bouncer verwalten …");
            app.Sees("testnetz");
            foreach (var tab in new[] { "Geräte", "Dateien", "Skripte", "Netze" })
            {
                app.Click(app.Find(tab));
                app.Snapshot(output, "bouncer-" + tab);
            }
            app.Click("CloseButton", ControlType.Button);
        });

        Step("1", "Nach dem Neustart sind Netze und Channels noch da", () =>
        {
            app.Close();
            app.Start();
            app.Click("Netze und Server");
            app.Find("Testnetz", ControlType.Text);
            app.Find("testnetz (localhost)", ControlType.Text);
            app.Click("CloseButton", ControlType.Button);
        });

        return Report();
    }

    private void AddNetwork(string name, int port, string channels)
    {
        app.Find("NameBox", ControlType.Edit, 30);
        app.Click("Neu", ControlType.Button);
        app.Type("NameBox", name);
        app.Type("HostBox", "localhost");
        app.Type("PortBox", port.ToString());
        app.Type("NickBox", Nick);
        app.Type("ChannelsBox", channels);
        app.Click("PrimaryButton");
    }

    private void ReceiveFile()
    {
        var content = Encoding.UTF8.GetBytes("Datei aus dem Test\n");
        var name = $"test-{Guid.NewGuid():N}.txt";
        // Adressen auf dem eigenen Rechner (127.x) lehnt der Client ab, deshalb die der Netzwerkkarte.
        var address = Dns.GetHostAddresses(Dns.GetHostName()).First(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a));
        var listener = new TcpListener(address, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var number = BitConverter.ToUInt32(address.GetAddressBytes().Reverse().ToArray());
        var sending = Task.Run(async () =>
        {
            using var peer = await listener.AcceptTcpClientAsync();
            var stream = peer.GetStream();
            await stream.WriteAsync(content);
            var acknowledged = new byte[4];
            await stream.ReadExactlyAsync(acknowledged);
        });
        Mara.Say(Nick, $"\u0001DCC SEND {name} {number} {port} {content.Length}\u0001");
        app.Click("Annehmen", ControlType.Button);
        // Stimmt die Adresse nicht mit der bekannten des Absenders überein, fragt der Client nach.
        Thread.Sleep(1000);
        if (app.TryFind("PrimaryButton", ControlType.Button) is { } confirm && !confirm.BoundingRectangle.IsEmpty) app.Click(confirm);
        var target = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", name);
        Wait.Until("die Datei ist angekommen", () => sending.IsCompleted && File.Exists(target) && new FileInfo(target).Length == content.Length, 40);
        sending.GetAwaiter().GetResult();
        listener.Stop();
    }

    private void LogIn()
    {
        const string password = "nur-fuer-den-test-7431";
        using (var owner = new Bot("Konto", Servers.Plain))
        {
            owner.Say("NickServ", "REGISTER " + password);
            owner.Expect("Account created");
        }
        var status = app.Find("Testnetz", ControlType.Button);
        app.RightClick(status);
        app.Click("NickServ und ChanServ …");
        app.Type(app.Find("Kontoname", ControlType.Edit), "Konto");
        app.Type(app.Find("Passwort", ControlType.Edit), password);
        app.Click("Anmelden", ControlType.Button);
        app.Sees("logged in");
        Require(!app.Text().Contains(password), "Das Passwort steht im Fenster.");
        app.Click("CloseButton", ControlType.Button);
        app.Click(status);
        Require(!app.Text().Contains(password), "Das Passwort steht im Chat.");
        var logs = Path.Combine(data, "logs");
        if (Directory.Exists(logs))
            foreach (var file in Directory.EnumerateFiles(logs, "*", SearchOption.AllDirectories))
            {
                using var reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
                Require(!reader.ReadToEnd().Contains(password), "Das Passwort steht im Log.");
            }
    }

    private void Hover(string message)
    {
        var line = app.Find(message);
        var box = line.BoundingRectangle;
        FlaUI.Core.Input.Mouse.Position = new(box.X + Math.Min(40, box.Width / 2), box.Y + box.Height / 2);
        FlaUI.Core.Input.Mouse.MoveBy(3, 0);
        Thread.Sleep(600);
    }

    private string Value(string id) => app.Find(id).Patterns.Value.Pattern.Value.Value;
    private string Input() => Value("InputBox");

    /// <summary>Das Textfeld mit dem Bericht ist das einzige große im Fenster.</summary>
    private string ReportText() => app.Window.FindAllDescendants(c => c.ByControlType(ControlType.Edit))
        .Select(e => e.Patterns.Value.PatternOrDefault?.Value.ValueOrDefault ?? "")
        .OrderByDescending(v => v.Length).FirstOrDefault() is { Length: > 100 } text ? text : throw new InvalidOperationException("Kein Berichtstext gefunden.");

    private static void Require(bool condition, string problem)
    {
        if (!condition) throw new InvalidOperationException(problem);
    }

    private void Step(string number, string title, Action action)
    {
        Console.WriteLine($"--- {number}: {title}");
        try
        {
            action();
            _results.Add((number, title, null));
            Console.WriteLine("    bestanden");
        }
        catch (Exception ex)
        {
            _results.Add((number, title, ex.Message));
            Console.WriteLine($"    FEHLGESCHLAGEN: {ex.Message}");
            try
            {
                app.Snapshot(output, "fehler-" + number.Replace('/', '-'));
                if (app.IsRunning) app.CloseDialogs();
                else app.Start();
            }
            catch (Exception next) { Console.WriteLine($"    Aufräumen: {next.Message}"); }
        }
    }

    private int Report()
    {
        var failed = _results.Count(r => r.Problem is not null);
        var table = new StringBuilder($"## Windows-Test: {_results.Count - failed} von {_results.Count} Punkten bestanden\n\n| Punkt | Was | Ergebnis |\n|---|---|---|\n");
        foreach (var (number, title, problem) in _results)
            table.AppendLine($"| {number} | {title} | {(problem is null ? "✅" : "❌ " + problem.ReplaceLineEndings(" ").Replace("|", "/"))} |");
        Console.WriteLine(table);
        File.WriteAllText(Path.Combine(output, "ergebnis.md"), table.ToString());
        if (Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY") is { Length: > 0 } summary) File.AppendAllText(summary, table.ToString());
        return failed;
    }
}

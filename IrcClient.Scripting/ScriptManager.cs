using IrcClient.Core;

namespace IrcClient.Scripting;

/// <param name="Extension">Dateiendung mit Punkt.</param>
public sealed record ScriptLanguage(string Name, string Extension, string Template);

/// <summary>Lädt alle Skripte eines Ordners und verbindet sie mit den Sitzungen. Gehört dem UI-Thread.</summary>
public sealed class ScriptManager(string folder, SynchronizationContext ui, Func<Conversation?> current) : IDisposable
{
    public static readonly IReadOnlyList<ScriptLanguage> Languages =
    [
        new("Python", ".py", T("""
            # /hallo name begrüßt jemanden
            def hallo(e):
                irc.reply("Hallo " + (e.text or "zusammen") + "!")

            irc.command("hallo", hallo)

            # Antwortet in Channels auf !zeit
            def text(e):
                if e.channel and e.text == "!zeit":
                    import time
                    e.reply(e.nick + ": es ist " + time.strftime("%H:%M"))

            irc.on("text", text)
            """)),
        new("JavaScript", ".js", T("""
            // /wuerfel 20 würfelt eine Zahl
            irc.command("wuerfel", e => {
              const seiten = Number(e.args[0]) || 6;
              irc.reply(`würfelt eine ${1 + Math.floor(Math.random() * seiten)} (von ${seiten})`);
            });

            // Eigener Eintrag im Rechtsklick-Menü der Nutzerliste
            irc.menu("nicklist", "Kaffee anbieten", e => irc.exec(`/me bietet ${e.nick} einen Kaffee an`));
            """)),
        new("mIRC", ".mrc", Script.Example),
    ];

    /// <summary>Fertiges Skript für den Befehl /sys. Die Einstellungen oben sind übersetzt, der Rest liegt in Templates/systeminfo.py.</summary>
    public static ScriptLanguage SystemInfo => new(T("Systemdaten (/sys)"), ".py", T("""
            # /sys sendet eine Zeile mit den Daten deines Rechners, /sys test zeigt sie nur dir.
            # Auch einzeln, z. B. /sys cpu ram. Rechnername, Benutzername und IP sind nie dabei.

            # Das zeigt /sys ohne Angabe. Möglich sind cpu, ram, gpu, os und uptime.
            SHOW = ["cpu", "ram", "gpu", "os", "uptime"]
            DECIMAL = ","
            DAYS = "T"
            USAGE = "So geht es: /sys [test] [cpu] [ram] [gpu] [os] [uptime]"
            NOTHING = "Keine Systemdaten lesbar."
            """).ReplaceLineEndings("\n") + "\n" + Resource("systeminfo.py"));

    private static string Resource(string name)
    {
        using var reader = new StreamReader(typeof(ScriptManager).Assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }

    private readonly List<ScriptHost> _hosts = [];
    private readonly List<IrcSession> _sessions = [];
    private readonly Dictionary<string, string> _errors = [];
    private Script _mirc = Script.Empty;

    public string Folder { get; } = folder;

    /// <summary>Zweiter Ordner für Skripte, die sich mehrere teilen. Eine gleichnamige Datei in <see cref="Folder"/> geht vor.</summary>
    public string? SharedFolder { get; init; }

    internal TimeSpan TimeLimit { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Ein Skript hat einen Fehler gemeldet oder die Skripte wurden neu geladen.</summary>
    public event Action? Changed;

    public IReadOnlyList<string> Files() =>
        [.. FilesIn(Folder).Union(SharedFolder is null ? [] : FilesIn(SharedFolder), StringComparer.Ordinal).Order(StringComparer.OrdinalIgnoreCase)];

    private static IEnumerable<string> FilesIn(string folder) => Directory.Exists(folder)
        ? Directory.EnumerateFiles(folder).Where(f => LanguageOf(f) is not null).Select(f => Path.GetFileName(f)!)
        : [];

    private string PathOf(string file)
    {
        var own = Path.Combine(Folder, file);
        return SharedFolder is null || File.Exists(own) ? own : Path.Combine(SharedFolder, file);
    }

    public string? ErrorOf(string file) => _errors.GetValueOrDefault(file);

    public static ScriptLanguage? LanguageOf(string file) =>
        Languages.FirstOrDefault(l => l.Extension.Equals(Path.GetExtension(file), StringComparison.OrdinalIgnoreCase));

    public void Load(IReadOnlyCollection<string> disabled)
    {
        foreach (var host in _hosts) host.Dispose();
        _hosts.Clear();
        _errors.Clear();
        var mirc = new List<string>();

        foreach (var file in Files().Where(f => !disabled.Contains(f, StringComparer.OrdinalIgnoreCase)))
        {
            string source;
            try { source = File.ReadAllText(PathOf(file)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _errors[file] = ex.Message;
                continue;
            }

            if (LanguageOf(file)!.Extension == ".mrc")
            {
                if (Script.Parse(source).Errors is [var error, ..]) _errors[file] = T("Zeile {0}: {1}", error.Line, error.Message);
                else mirc.Add(source);
            }
            else _hosts.Add(new ScriptHost(file, source, ui, current, (window, message) => OnError(file, window, message), TimeLimit));
        }

        _mirc = Script.Parse(string.Join('\n', mirc));
        foreach (var session in _sessions) session.Script = _mirc;
        Changed?.Invoke();
    }

    /// <summary>Skripte laden in eigenen Threads. Vorher kennt der Client ihre Befehle und Ereignisse noch nicht.</summary>
    public Task WhenLoadedAsync() => Task.WhenAll(_hosts.Select(h => h.Loaded));

    public void Attach(IrcSession session)
    {
        _sessions.Add(session);
        session.Script = _mirc;
        session.ExternalCommand = (window, name, arguments) => _hosts.Any(h => h.RunCommand(window, name, arguments));
        session.ScriptEventRaised += (kind, window, nick, text) =>
        {
            foreach (var host in _hosts) host.RaiseEvent(kind, window, nick, text);
        };
    }

    public void Detach(IrcSession session) => _sessions.Remove(session);

    /// <summary>Alle Menüeinträge der Skripte. Ein Titel "-" steht für eine Trennlinie.</summary>
    public IEnumerable<(string Title, Action<Conversation, string> Run)> MenuItems(MenuKind kind)
    {
        foreach (var item in _mirc.MenuItems.Where(m => m.Menu == kind))
            yield return (item.Title, (window, nick) => _ = window.Session.RunScriptAsync(window, item.Commands, nick, nick));
        foreach (var host in _hosts)
            foreach (var title in host.MenuTitles(kind))
                yield return (title, (window, nick) => host.RunMenu(window, kind, title, nick));
    }

    private void OnError(string file, Conversation? window, string message)
    {
        _errors[file] = message[(file.Length + 2)..];
        (window ?? current())?.AddError(T("Skript {0}", message));
        Changed?.Invoke();
    }

    public void Dispose()
    {
        foreach (var host in _hosts) host.Dispose();
        _hosts.Clear();
    }
}

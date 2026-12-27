using System.Reflection;
using Velopack;
using Velopack.Sources;

namespace IrcClient;

/// <summary>Sucht und lädt neue Versionen. Installiert wird erst beim Neustart oder beim Beenden.</summary>
public sealed class Updater
{
    // Der Build trägt das Repo ein, in dem er läuft (UpdateRepository in IrcClient.csproj).
    internal static readonly string Repository = Assembly.GetExecutingAssembly()
        .GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "UpdateRepository").Value!;

    private readonly UpdateManager _manager;
    private UpdateInfo? _ready;
    private bool _busy;

    /// <param name="source">Ordner oder HTTPS-Adresse mit Updates, leer für die Releases auf GitHub.</param>
    public Updater(string source)
    {
        _manager = source.Length == 0 ? new UpdateManager(new GithubSource(Repository, null, prerelease: false))
            : source.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? throw new ArgumentException(T("Updates kommen nur über HTTPS."))
            : new UpdateManager(source);
    }

    /// <summary>Eine Version ist geladen und wartet auf den Neustart.</summary>
    public event Action? Ready;

    public string? ReadyVersion => _ready?.TargetFullRelease.Version.ToString();

    public string CurrentVersion => _manager.CurrentVersion?.ToString()
        ?? (Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "?");

    /// <summary>Sucht nach einer neuen Version, lädt sie und beschreibt das Ergebnis.</summary>
    public async Task<string> CheckAsync()
    {
        if (!_manager.IsInstalled) return T("Automatische Updates gibt es nur in der installierten Version.");
        if (_busy) return T("Die Suche läuft bereits.");
        _busy = true;
        try
        {
            var found = await _manager.CheckForUpdatesAsync();
            if (found is null) return T("Du hast die neueste Version.");
            if (found.TargetFullRelease.Version.ToString() != ReadyVersion)
            {
                await _manager.DownloadUpdatesAsync(found);
                _ready = found;
                Ready?.Invoke();
            }
            return T("Version {0} ist geladen und wird beim nächsten Start installiert.", ReadyVersion);
        }
        catch (Exception ex) // Netz, Dateisystem oder Velopack selbst: Ein Update darf den Client nie stören.
        {
            return T("Updates sind gerade nicht erreichbar: {0}", ex.Message);
        }
        finally { _busy = false; }
    }

    /// <summary>Installiert die geladene Version, sobald sich der Client beendet hat.</summary>
    public void InstallAfterExit(bool restart)
    {
        if (_ready is not { } ready) return;
        try { _manager.WaitExitThenApplyUpdates(ready.TargetFullRelease, silent: true, restart: restart); }
        catch (Exception) { } // Die geladene Version bleibt liegen, der nächste Start versucht es erneut.
    }
}

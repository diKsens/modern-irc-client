using System.Text;
using System.Text.Json;

namespace IrcClient.Core;

public sealed record BouncerEndpoint(string Host, int Port, bool Tls);

public sealed record BouncerChannel(string Name, bool Joined, bool HasKey);

public sealed record BouncerDevice(string Name, string Added, bool Current);

public sealed record BouncerFile(string Name, string Sender, long Size, string Received);

/// <summary>Ein Netz, wie es der Bouncer führt. Passwörter nennt er nie, nur ob eines gespeichert ist.</summary>
public sealed record BouncerNetwork
{
    public string Name { get; init; } = "";
    public string Host { get; init; } = "";
    public int Port { get; init; } = 6697;
    public bool Tls { get; init; } = true;
    public List<BouncerEndpoint> Fallbacks { get; init; } = [];
    public string Nick { get; init; } = "";
    public string RealName { get; init; } = "";
    public string Account { get; init; } = "";
    public bool HasAccountPassword { get; init; }
    public bool HasServerPassword { get; init; }
    public List<BouncerChannel> Channels { get; init; } = [];
    public List<string> AutoOp { get; init; } = [];
    public string OpService { get; init; } = "ChanServ";
    public string OpText { get; init; } = "OP $chan";
    /// <summary>Null für den Standardtext des Bouncers, leer für nie abwesend.</summary>
    public string? Away { get; init; }
    public bool KeepNick { get; init; } = true;
    public bool Online { get; init; }
    public string Server { get; init; } = "";
    public List<string> Accept { get; init; } = [];
    public List<string> Scripts { get; init; } = [];
    public List<BouncerFile> Files { get; init; } = [];
}

/// <summary>Ein Netz, das ein Admin des Bouncers zur Auswahl stellt.</summary>
public sealed record BouncerOffer(string Name, string Host, int Port, bool Tls, List<BouncerEndpoint>? Fallbacks = null, string OpService = "ChanServ", string OpText = "OP $chan");

/// <param name="ManageScripts">Ob der Nutzer Skripte hochladen und ändern darf. Null bei einem Bouncer, der das noch nicht kann.</param>
/// <param name="Admin">Ob der Nutzer Netze frei anlegen darf, sonst wählt er aus <paramref name="Available"/>. Null bei einem Bouncer ohne diese Rolle.</param>
public sealed record BouncerState(List<BouncerNetwork> Networks, List<BouncerDevice> Devices, bool? ManageScripts = null, bool? Admin = null,
    List<BouncerOffer>? Available = null);

/// <summary>
/// Verwaltung des eigenen Bouncers. Fragen und Antworten sind JSON in privaten Nachrichten an "*modernirc",
/// auf mehrere Zeilen verteilt: "ADMIN nummer weitere stück". Nichts davon geht ins Netz oder steht im Verlauf.
/// </summary>
public sealed partial class IrcSession
{
    private const int AdminChunk = 350;
    private const int MaxAdminRequest = 16 * 1024;
    /// <summary>Ein ganzes Skript mit 100 000 Zeichen, im schlimmsten Fall jedes als \u….</summary>
    private const int MaxAdminScript = 6 * 100_000 + MaxAdminRequest;
    private const int MaxAdminAnswer = 2 * 1024 * 1024;

    private static readonly JsonSerializerOptions AdminJson = new(JsonSerializerDefaults.Web);

    private sealed class AdminRequest
    {
        public readonly StringBuilder Answer = new();
        public readonly TaskCompletionSource<string> Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private readonly Dictionary<int, AdminRequest> _adminRequests = [];
    private int _lastAdminRequest;

    /// <summary>So lange darf der Bouncer für eine Antwort brauchen.</summary>
    internal TimeSpan AdminTimeout { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>Ob sich der Bouncer von hier aus verwalten lässt.</summary>
    public bool HasBouncerAdmin { get; private set; }

    public async Task<BouncerState> BouncerStateAsync()
    {
        var answer = await AdminAsync(new() { ["op"] = "get" });
        try
        {
            var state = answer.Deserialize<BouncerState>(AdminJson);
            if (state is { Networks: not null, Devices: not null }) return state;
        }
        catch (JsonException) { }
        throw new IOException(T("Der Bouncer antwortet nicht wie erwartet."));
    }

    /// <summary>Ein Auftrag an den Bouncer, mit "op" und je nach Auftrag weiteren Feldern.</summary>
    /// <returns>Die Antwort.</returns>
    /// <exception cref="IOException">Der Bouncer lehnt ab oder antwortet nicht.</exception>
    public async Task<JsonElement> AdminAsync(Dictionary<string, object?> request)
    {
        if (!HasBouncerAdmin || !_registered) throw new IOException(T("Die Verbindung zum Bouncer ist getrennt."));
        // Der Standard schreibt alles außer ASCII als \u…, so lässt sich überall trennen.
        var json = JsonSerializer.Serialize(request, AdminJson);
        if (json.Length > (request.GetValueOrDefault("op") is "writeScript" ? MaxAdminScript : MaxAdminRequest)) throw new IOException(T("Das ist zu viel auf einmal."));

        var id = ++_lastAdminRequest;
        var pending = _adminRequests[id] = new();
        try
        {
            for (var at = 0; at < json.Length; at += AdminChunk)
            {
                var more = at + AdminChunk < json.Length ? 1 : 0;
                // Zum Bouncer, nicht ins Netz: ohne Flutschutz.
                await SendAsync($"PRIVMSG {ReadModule} :ADMIN {id} {more} {json.Substring(at, Math.Min(AdminChunk, json.Length - at))}", urgent: true);
            }
            var text = await pending.Done.Task.WaitAsync(AdminTimeout);
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("ok", out var ok))
            {
                if (ok.ValueKind == JsonValueKind.True) return root.Clone();
                if (root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String) throw new IOException(error.GetString());
            }
            throw new IOException(T("Der Bouncer antwortet nicht wie erwartet."));
        }
        catch (TimeoutException) { throw new IOException(T("Der Bouncer antwortet nicht.")); }
        catch (JsonException) { throw new IOException(T("Der Bouncer antwortet nicht wie erwartet.")); }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException) { throw new IOException(ex.Message, ex); }
        finally { _adminRequests.Remove(id); }
    }

    /// <summary>"ADMIN ON 1" beim Anmelden, danach "ADMIN nummer weitere stück".</summary>
    private void OnAdminReply(string line)
    {
        var words = line.Split(' ', 4);
        if (words is ["ADMIN", "ON", ..])
        {
            HasBouncerAdmin = _isOwnBouncer;
            return;
        }
        if (words.Length < 4 || !int.TryParse(words[1], out var id) || !_adminRequests.TryGetValue(id, out var request)) return;
        if (request.Answer.Length + words[3].Length > MaxAdminAnswer)
        {
            request.Done.TrySetException(new IOException(T("Der Bouncer antwortet nicht wie erwartet.")));
            return;
        }
        request.Answer.Append(words[3]);
        if (words[2] == "0") request.Done.TrySetResult(request.Answer.ToString());
    }

    private void ResetAdmin()
    {
        HasBouncerAdmin = false;
        foreach (var request in _adminRequests.Values) request.Done.TrySetException(new IOException(T("Die Verbindung zum Bouncer ist getrennt.")));
        _adminRequests.Clear();
    }
}

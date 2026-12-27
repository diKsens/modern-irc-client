using System.Collections.ObjectModel;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;

namespace IrcClient.Core;

public sealed record IrcSessionOptions(string Host, int Port, bool UseTls, string Nick)
{
    public IReadOnlyList<string> Channels { get; init; } = [];
    public string? ServerPassword { get; init; }
    /// <summary>PEM-Datei mit Zertifikat und Schlüssel, leer ohne. Nur mit TLS.</summary>
    public string ClientCertificate { get; init; } = "";
    /// <summary>Passwort des Benutzerkontos, für SASL und für $passwort in den Regeln.</summary>
    public string? AccountPassword { get; init; }
    /// <summary>Name des Benutzerkontos, leer für den Nick.</summary>
    public string Account { get; init; } = "";
    /// <summary>Schon beim Verbinden anmelden, wenn der Server das kann.</summary>
    public bool UseSasl { get; init; } = true;
    /// <summary>Was nach dem Verbinden geschieht, in dieser Reihenfolge.</summary>
    public IReadOnlyList<ConnectRule> Rules { get; init; } = [];
    public IReadOnlyList<string> Friends { get; init; } = [];
}

public enum SessionState { Disconnected, Connecting, Connected }

public sealed record ChannelListEntry(string Name, int Users, string Topic);

/// <summary>
/// Eine Verbindung zu einem Netz mit allen Channels, Nutzern und privaten Chats.
/// Alle Aufrufe und Ereignisse laufen im Kontext, in dem <see cref="RunAsync"/> gestartet wurde (im Client der UI-Thread).
/// </summary>
public sealed partial class IrcSession : Observable
{
    private const string Version = "Modern IRC Client";
    private static readonly TimeSpan PingInterval = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan ReplyInterval = TimeSpan.FromSeconds(2);

    private IrcSessionOptions _options;
    private readonly CancellationTokenSource _stop = new();
    private readonly List<string> _ignored = [];
    private readonly List<ChannelListEntry> _channelList = [];

    private IrcConnection? _connection;
    private string _nick;
    private string _hostMask = "";
    private SessionState _state;
    private DateTime _lastReceived;
    private DateTime _lastCtcpReply;
    private bool _registered;
    private bool _quitting;

    public IrcSession(IrcSessionOptions options)
    {
        _options = options;
        _nick = options.Nick;
        _friends.AddRange(options.Friends);
        Status = new Conversation(this, ConversationKind.Status, options.Host);
        Conversations = [Status];
        ActiveConversation = Status;
    }

    public ServerFeatures Features { get; private set; } = new();
    public Conversation Status { get; }
    public ObservableCollection<Conversation> Conversations { get; }
    public IReadOnlyList<ChannelListEntry> ChannelList => _channelList;
    public IReadOnlyList<string> Ignored => _ignored;

    /// <summary>Das gerade sichtbare Fenster. Antworten auf Befehle wie /whois erscheinen dort.</summary>
    public Conversation? ActiveConversation { get; set; }

    /// <summary>Zeigt, wer Channels betritt und verlässt. Die Nutzerliste stimmt auch ohne diese Zeilen.</summary>
    public JoinPartMode JoinParts { get; set; }
    /// <summary>Wörter, die neben dem eigenen Nick als Erwähnung zählen.</summary>
    public IReadOnlyList<string> Keywords { get; set; } = [];
    /// <summary>Antworten im Text erkennen und Reaktionen empfangen.</summary>
    public bool ShowReplies { get; set; } = true;

    public string Nick { get => _nick; private set => Set(ref _nick, value); }
    public SessionState State { get => _state; private set => Set(ref _state, value); }

    public event Action<Conversation>? ActivationRequested;
    /// <summary>Meldet Fortschritt der Channel-Liste, der Wert ist true, sobald sie vollständig ist.</summary>
    public event Action<bool>? ChannelListChanged;

    /// <summary>Eine neue Zeile in einem Fenster, z. B. für Logs und Benachrichtigungen.</summary>
    public event Action<Conversation, ChatLine>? LineAdded;
    /// <summary>Ein privater Chat heißt jetzt anders, weil die Gegenseite ihren Nick gewechselt hat. Der zweite Wert ist der alte Name.</summary>
    public event Action<Conversation, string>? Renamed;

    internal void RaiseLineAdded(Conversation conversation, ChatLine line) => LineAdded?.Invoke(conversation, line);

    /// <summary>Ersetzt in Tests die Netzwerkverbindung.</summary>
    internal Func<string, Task>? Outgoing { get; set; }

    /// <summary>Hält die Verbindung, bis der Nutzer sie mit <see cref="QuitAsync"/> beendet.</summary>
    public async Task RunAsync()
    {
        var attempt = 0;
        while (!_stop.IsCancellationRequested)
        {
            var wasRegistered = false;
            try
            {
                await RunConnectionAsync(_stop.Token);
                if (!_quitting)
                {
                    Status.Add(new(LineKind.Error, "", T("Der Server hat die Verbindung beendet.")));
                    Note(T("Der Server hat die Verbindung beendet."));
                }
            }
            catch (TransportUpgrade) { }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
            catch (Exception ex) when (ex is IOException or SocketException or AuthenticationException
                                           or InvalidDataException or TimeoutException or ObjectDisposedException)
            {
                if (!_quitting)
                {
                    Status.Add(new(LineKind.Error, "", T("Verbindungsfehler: {0}", ex.Message)));
                    ProblemLog.Error(ReportName, ex);
                }
            }
            finally
            {
                wasRegistered = _registered;
                MarkDisconnected();
            }

            if (_quitting || _stop.IsCancellationRequested) break;
            if (_upgrading)
            {
                _upgrading = false;
                continue;
            }

            attempt = wasRegistered ? 1 : attempt + 1;
            var delay = Math.Min(5 << Math.Min(attempt - 1, 6), 300);
            Status.Add(new(LineKind.Info, "", T("Neuer Versuch in {0} Sekunden.", delay)));
            try { await Task.Delay(TimeSpan.FromSeconds(delay), _stop.Token); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task RunConnectionAsync(CancellationToken stop)
    {
        ApplyStoredTransport();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stop);
        await using var connection = new IrcConnection();
        _connection = connection;
        State = SessionState.Connecting;
        Status.Add(new(LineKind.Info, "", T("Verbinde mit {0}:{1} …", _options.Host, _options.Port)));

        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            using var certificate = _options.UseTls && _options.ClientCertificate.Length > 0 ? Core.ClientCertificate.Load(_options.ClientCertificate) : null;
            try { await connection.ConnectAsync(_options.Host, _options.Port, _options.UseTls, timeout.Token, certificate); }
            catch (OperationCanceledException) when (!stop.IsCancellationRequested)
            {
                throw new TimeoutException(T("Der Server antwortet nicht."));
            }
        }
        Status.Add(new(LineKind.Info, "", T("Verbunden, {0}", connection.TransportInfo)));
        Note(T("Verbunden, {0}", connection.TransportInfo));

        Features = new ServerFeatures();
        _lastReceived = DateTime.UtcNow;
        await RegisterAsync();

        var watchdog = WatchConnectionAsync(linked.Token);
        var reader = ReadAsync(connection, linked.Token);
        var friends = WatchFriendsAsync(linked.Token);
        try
        {
            await await Task.WhenAny(reader, watchdog, friends);
        }
        finally
        {
            linked.Cancel();
            try { await Task.WhenAll(reader, watchdog, friends); }
            catch (Exception) { } // Der erste Fehler wird bereits weitergereicht.
        }
    }

    private async Task ReadAsync(IrcConnection connection, CancellationToken ct)
    {
        var reported = false;
        await foreach (var line in connection.ReadLinesAsync(ct))
        {
            _lastReceived = DateTime.UtcNow;
            if (IrcMessage.Parse(line) is not { } message) continue;
            try { await HandleAsync(message); }
            catch (Exception ex) when (ex is not (IOException or SocketException or OperationCanceledException or ObjectDisposedException))
            {
                // Eine unsinnige Zeile soll nicht die ganze Verbindung kosten.
                if (!reported)
                {
                    Status.Add(new(LineKind.Error, "", T("Der Server hat eine fehlerhafte Zeile geschickt, sie wurde übergangen.")));
                    // Der Befehl kommt vom Server, also nur durchlassen, was wie einer aussieht.
                    var command = string.Concat(message.Command.Where(char.IsAsciiLetterOrDigit).Take(12));
                    ProblemLog.Error($"{ReportName}, {command}", ex);
                }
                reported = true;
            }
        }
    }

    /// <summary>Erkennt tote Verbindungen, die TCP allein erst nach Minuten bemerkt.</summary>
    private async Task WatchConnectionAsync(CancellationToken ct)
    {
        while (true)
        {
            await Task.Delay(TimeSpan.FromSeconds(15), ct);
            var silence = DateTime.UtcNow - _lastReceived;
            if (silence > PingInterval * 2) throw new TimeoutException(T("Der Server antwortet nicht mehr."));
            if (silence > PingInterval) await SendAsync("PING :lag", true);
        }
    }

    private void MarkDisconnected()
    {
        var wasConnected = _registered;
        _registered = false;
        _connection = null;
        State = SessionState.Disconnected;
        _isonPending = 0;
        _online.Clear();
        ResetMonitor();
        ResetTagged();
        if (wasConnected) _lastConnected = DateTimeOffset.UtcNow + _clockOffset;
        _enabled.Clear();
        ResetHistory();
        ForgetClients();
        ResetModeration();
        _askedIn.Clear();
        _shownNames.Clear();
        _shownModes.Clear();
        EndAllEncryption(T("Die Verschlüsselung ist beendet, weil die Verbindung getrennt wurde."));
        FriendsChanged?.Invoke();
        foreach (var conversation in Conversations.Where(c => c.Kind == ConversationKind.Channel))
        {
            if (wasConnected && conversation.IsJoined) conversation.Add(new(LineKind.Error, "", T("Verbindung getrennt.")));
            conversation.IsJoined = false;
            conversation.Users = [];
        }
    }

    public async Task QuitAsync(string reason = "")
    {
        if (_quitting) return;
        _quitting = true;
        foreach (var transfer in Transfers.ToList()) transfer.Cancel();
        try
        {
            if (_registered)
            {
                await SendAsync($"QUIT :{(reason.Length > 0 ? reason : Version)}", true);
                await Task.Delay(200);
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException) { }
        _stop.Cancel();
    }

    /// <summary>Schließt ein Fenster. Ein Channel wird dabei verlassen.</summary>
    public async Task CloseAsync(Conversation conversation)
    {
        if (conversation.Kind == ConversationKind.Status) return;
        if (conversation is { Kind: ConversationKind.Channel, IsJoined: true }) await SendAsync($"PART {conversation.Name}");
        conversation.Chat?.Dispose();
        await StopEncryptionAsync(conversation);
        Conversations.Remove(conversation);
    }

    public Conversation OpenQuery(string nick)
    {
        var query = Find(nick) ?? Create(ConversationKind.Query, nick);
        ActivationRequested?.Invoke(query);
        return query;
    }

    /// <summary>Jemand hat /list getippt, die Oberfläche soll die Liste mit diesem Filter zeigen.</summary>
    public event Action<string>? ChannelListRequested;

    /// <param name="filter">Channels oder andere Angaben für LIST, leer für alle.</param>
    public Task RequestChannelListAsync(string filter = "")
    {
        _channelList.Clear();
        return SendAsync($"LIST {filter}".TrimEnd());
    }

    internal int CompareUsers(ChannelUser a, ChannelUser b)
    {
        var rank = Rank(a).CompareTo(Rank(b));
        return rank != 0 ? rank : Features.Compare(a.Nick, b.Nick);

        int Rank(ChannelUser user) => user.Modes.Length == 0 ? int.MaxValue : Features.PrefixModes.IndexOf(user.Modes[0]);
    }

    private ChannelUser MakeUser(string nick, IEnumerable<char> modes)
    {
        var sorted = string.Concat(Features.PrefixModes.Where(modes.Contains));
        var symbol = sorted.Length == 0 ? "" : Features.PrefixSymbols[Features.PrefixModes.IndexOf(sorted[0])].ToString();
        return new ChannelUser(nick, sorted, symbol);
    }

    private Conversation? Find(string name) =>
        Conversations.FirstOrDefault(c => c.Kind is ConversationKind.Channel or ConversationKind.Query && Features.Same(c.Name, name));

    private Conversation Create(ConversationKind kind, string name)
    {
        var conversation = new Conversation(this, kind, name);
        Conversations.Add(conversation);
        return conversation;
    }

    private Conversation Active => ActiveConversation is { } active && Conversations.Contains(active) ? active : Status;

    private async Task SendAsync(string line, bool urgent = false)
    {
        line = ExpectEcho(line);
        IrcConnection.Validate(line);
        if (Outgoing is not null) await Outgoing(line);
        else if (_connection is { } connection) await connection.SendAsync(line, urgent, _stop.Token);
        else throw new InvalidOperationException(T("Nicht verbunden."));
    }

    /// <summary>Der Server stellt beim Weiterleiten ":nick!user@host " voran, das zählt zu den 512 Bytes.</summary>
    private int TextBudget(string command, string target)
    {
        var mask = _hostMask.Length > 0 ? _hostMask.Length : Nick.Length + 1 + 11 + 1 + 63;
        return Math.Max(64, IrcConnection.MaxLineBytes - Encoding.UTF8.GetByteCount($":{command} {target} : ") - mask);
    }

    private static string UserName(string nick)
    {
        var name = string.Concat(nick.Where(char.IsAsciiLetterOrDigit));
        return name.Length == 0 ? "user" : name[..Math.Min(name.Length, 10)].ToLowerInvariant();
    }
}

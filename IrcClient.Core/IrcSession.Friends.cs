namespace IrcClient.Core;

/// <summary>Freundesliste wie /notify in mIRC, abgefragt mit ISON aus RFC 2812 oder, wenn der Server es kann, mit MONITOR aus IRCv3.</summary>
public sealed partial class IrcSession
{
    private static readonly TimeSpan FriendInterval = TimeSpan.FromSeconds(60);

    private readonly List<string> _friends = [];
    private readonly List<string> _online = [];
    private readonly HashSet<string> _isonFound = [];
    private int _isonPending;
    private readonly HashSet<string> _monitored = [];
    private bool _monitorFull;

    private bool UsesMonitor => Features.MonitorLimit is not null && !_monitorFull;

    private void ResetMonitor()
    {
        _monitored.Clear();
        _monitorFull = false;
    }

    public IReadOnlyList<string> Friends => _friends;
    public IReadOnlyList<string> OnlineFriends => _online;

    /// <summary>Die Liste oder der Onlinestatus hat sich geändert.</summary>
    public event Action? FriendsChanged;
    /// <summary>Ein Freund ist online (true) oder offline (false) gegangen.</summary>
    public event Action<string, bool>? FriendPresenceChanged;

    public bool IsFriend(string nick) => _friends.Any(f => Features.Same(f, nick));

    public void AddFriend(string nick)
    {
        if (nick.Length == 0 || nick.Contains(' ') || IsFriend(nick)) return;
        _friends.Add(nick);
        FriendsChanged?.Invoke();
        if (_registered) QueryFriends();
    }

    public void RemoveFriend(string nick)
    {
        _online.RemoveAll(f => Features.Same(f, nick));
        if (_friends.RemoveAll(f => Features.Same(f, nick)) == 0) return;
        if (_monitored.Remove(Features.Fold(nick))) Post($"MONITOR - {nick}");
        FriendsChanged?.Invoke();
    }

    private async Task WatchFriendsAsync(CancellationToken ct)
    {
        while (true)
        {
            await Task.Delay(FriendInterval, ct);
            _isonPending = 0; // Eine verlorene Antwort darf die Abfrage nicht dauerhaft anhalten.
            if (_registered) QueryFriends();
        }
    }

    private void QueryFriends()
    {
        if (UsesMonitor)
        {
            // Einmal eintragen genügt, der Server meldet Änderungen von selbst.
            foreach (var chunk in _friends.Where(f => _monitored.Add(Features.Fold(f))).Chunk(12).ToList()) Post($"MONITOR + {string.Join(',', chunk)}");
            return;
        }
        if (_friends.Count == 0 || _isonPending > 0) return;
        _isonFound.Clear();
        var chunks = _friends.Chunk(12).ToList(); // Passt auch mit langen Nicks in eine Zeile.
        _isonPending = chunks.Count;
        foreach (var chunk in chunks) Post($"ISON {string.Join(' ', chunk)}");
    }

    private void OnIson(string nicks)
    {
        foreach (var nick in nicks.Split(' ', StringSplitOptions.RemoveEmptyEntries)) _isonFound.Add(Features.Fold(nick));
        if (_isonPending == 0 || --_isonPending > 0) return;

        foreach (var friend in _friends.ToList()) SetOnline(friend, _isonFound.Contains(Features.Fold(friend)));
        FriendsChanged?.Invoke();
    }

    private void SetOnline(string friend, bool isOnline)
    {
        if (isOnline == _online.Contains(friend)) return;
        if (isOnline) _online.Add(friend);
        else _online.Remove(friend);
        Info(Status, T("{0} ist jetzt {1}", friend, (isOnline ? T("online") : T("offline"))));
        FriendPresenceChanged?.Invoke(friend, isOnline);
    }

    /// <summary>730 ist online, 731 offline, 734 die volle Liste.</summary>
    private bool OnMonitorReply(IrcMessage m)
    {
        switch (m.Command)
        {
            case "730" or "731":
                foreach (var entry in m.Last.Split(',', StringSplitOptions.RemoveEmptyEntries))
                    if (_friends.FirstOrDefault(f => Features.Same(f, entry.Split('!', 2)[0])) is { } friend) SetOnline(friend, m.Command == "730");
                FriendsChanged?.Invoke();
                return true;
            case "732" or "733": return false;
            case "734":
                _monitorFull = true;
                QueryFriends();
                return true;
            default: return false;
        }
    }
}

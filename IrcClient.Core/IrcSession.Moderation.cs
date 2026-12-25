using System.Text.RegularExpressions;

namespace IrcClient.Core;

public sealed record BanEntry(string Mask, string By, DateTime? Since);

/// <summary>Automatischer Schutz für einen Channel. Er greift nur, solange der Nutzer dort Operator ist.</summary>
public sealed class ChannelGuard
{
    public bool StopsFlood { get; set; }
    public int FloodLines { get; set; } = 6;
    public int FloodSeconds { get; set; } = 5;
    /// <summary>Zusätzlich zum Kick für <see cref="BanMinutes"/> bannen.</summary>
    public bool BansFlooders { get; set; }
    public int BanMinutes { get; set; } = 10;
    public bool StopsJoinWaves { get; set; }
    public int Joins { get; set; } = 8;
    public int JoinSeconds { get; set; } = 10;
    /// <summary>So lange bleibt der Channel nach einer Join-Welle nur für Eingeladene offen.</summary>
    public int LockMinutes { get; set; } = 5;

    public bool IsActive => StopsFlood || StopsJoinWaves;
}

/// <param name="Flags">Gesetzte Modi ohne Schlüssel und Limit.</param>
public sealed record ChannelModes(IReadOnlySet<char> Flags, string Key, int Limit)
{
    public static ChannelModes Parse(string modes, ServerFeatures features)
    {
        var fields = modes.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var flags = new HashSet<char>();
        var (key, limit, next) = ("", 0, 1);
        foreach (var mode in fields.Length > 0 ? fields[0].TrimStart('+') : "")
        {
            var parameter = features.ModeTakesParameter(mode, adding: true) && next < fields.Length ? fields[next++] : "";
            if (mode == 'k') key = parameter;
            else if (mode == 'l') _ = int.TryParse(parameter, out limit);
            else flags.Add(mode);
        }
        return new(flags, key, limit);
    }

    /// <summary>Die Änderungen von diesem Stand zum anderen, jeweils mit Vorzeichen und Parameter.</summary>
    public IEnumerable<(string Mode, string Parameter)> ChangesTo(ChannelModes other)
    {
        foreach (var flag in other.Flags.Except(Flags)) yield return ($"+{flag}", "");
        foreach (var flag in Flags.Except(other.Flags)) yield return ($"-{flag}", "");
        if (Key != other.Key)
        {
            if (Key.Length > 0) yield return ("-k", Key);
            if (other.Key.Length > 0) yield return ("+k", other.Key);
        }
        if (Limit != other.Limit) yield return other.Limit > 0 ? ("+l", other.Limit.ToString()) : ("-l", "");
    }
}

public sealed partial class IrcSession
{
    /// <summary>Nach einem Netsplit kommen alle auf einmal zurück, das ist keine Welle.</summary>
    [GeneratedRegex(@"^[\w*-]+(\.[\w*-]+)+ [\w*-]+(\.[\w*-]+)+$")]
    private static partial Regex NetsplitPattern();

    private readonly Dictionary<string, (List<BanEntry> Bans, TaskCompletionSource<IReadOnlyList<BanEntry>> Result)> _banRequests = [];
    private readonly Dictionary<(string Channel, string Sender), Queue<DateTime>> _recentLines = [];
    private readonly Dictionary<string, Queue<DateTime>> _recentJoins = [];
    private readonly HashSet<string> _splitNicks = [];
    private readonly HashSet<string> _lockedChannels = [];

    /// <summary>Liefert den Schutz für einen Channel, null für keinen.</summary>
    public Func<string, ChannelGuard?>? FindGuard { get; set; }
    /// <summary>Im Test kürzer.</summary>
    internal TimeSpan GuardMinute { get; init; } = TimeSpan.FromMinutes(1);
    internal TimeSpan BanListWait { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>Ob der Nutzer in diesem Channel Modi und Banns ändern darf.</summary>
    public bool IsOperator(Conversation channel)
    {
        if (channel is not { Kind: ConversationKind.Channel, IsJoined: true } || channel.FindUser(Nick) is not { } me) return false;
        var lowest = Math.Max(0, Features.PrefixModes.IndexOf('o'));
        return me.Modes.Any(m => Features.PrefixModes.IndexOf(m) is >= 0 and var rank && rank <= lowest);
    }

    /// <summary>Ob der Nutzer das Topic ändern darf: ohne +t jeder im Channel, sonst ab Halb-Op.</summary>
    public bool CanSetTopic(Conversation channel)
    {
        if (channel is not { Kind: ConversationKind.Channel, IsJoined: true } || channel.FindUser(Nick) is not { } me) return false;
        return !ChannelModes.Parse(channel.Modes, Features).Flags.Contains('t') || IsOperator(channel) || me.Modes.Contains('h');
    }

    /// <summary>Setzt das Topic, leer löscht es. Die Anzeige folgt erst der Bestätigung des Servers.</summary>
    /// <exception cref="IOException">Nicht verbunden.</exception>
    public async Task SetTopicAsync(Conversation channel, string topic)
    {
        try { await SendAsync($"TOPIC {channel.Name} :{topic.ReplaceLineEndings(" ")}"); }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or OperationCanceledException) { throw new IOException(ex.Message, ex); }
    }

    /// <exception cref="IOException">Der Server gibt die Liste nicht heraus.</exception>
    public async Task<IReadOnlyList<BanEntry>> LoadBansAsync(Conversation channel)
    {
        var key = Features.Fold(channel.Name);
        if (!_banRequests.TryGetValue(key, out var request))
        {
            _banRequests[key] = request = ([], new(TaskCreationOptions.RunContinuationsAsynchronously));
            try { await SendAsync($"MODE {channel.Name} b"); }
            catch (Exception ex) when (ex is InvalidOperationException or OperationCanceledException or IOException)
            {
                _banRequests.Remove(key);
                throw new IOException(ex.Message, ex);
            }
        }
        try { return await request.Result.Task.WaitAsync(BanListWait); }
        catch (TimeoutException ex)
        {
            _banRequests.Remove(key);
            throw new IOException(T("Der Server antwortet nicht."), ex);
        }
    }

    public Task BanAsync(Conversation channel, string mask) => ChangeModesAsync(channel, [("+b", mask.Contains('!') || mask.Contains('@') ? mask : mask + "!*@*")]);

    public Task UnbanAsync(Conversation channel, string mask) => ChangeModesAsync(channel, [("-b", mask)]);

    /// <exception cref="IOException">Nicht verbunden oder ein Wert enthält unerlaubte Zeichen.</exception>
    public async Task ChangeModesAsync(Conversation channel, IEnumerable<(string Mode, string Parameter)> changes)
    {
        try
        {
            // Drei Modi pro Zeile sind nach RFC 2812 immer erlaubt.
            foreach (var chunk in changes.Chunk(3))
            {
                if (chunk.Any(c => c.Parameter.Any(char.IsWhiteSpace) || c.Parameter.StartsWith(':'))) throw new ArgumentException(T("Leerzeichen sind hier nicht erlaubt."));
                await SendAsync($"MODE {channel.Name} {string.Concat(chunk.Select(c => c.Mode))} {string.Join(' ', chunk.Select(c => c.Parameter).Where(p => p.Length > 0))}".TrimEnd());
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or OperationCanceledException) { throw new IOException(ex.Message, ex); }
    }

    /// <returns>Ob die Zeile zu einer Abfrage von <see cref="LoadBansAsync"/> gehört und nicht angezeigt werden soll.</returns>
    private bool OnBanList(IrcMessage m, bool isEnd)
    {
        var key = Features.Fold(m[1]);
        if (!_banRequests.TryGetValue(key, out var request)) return false;
        if (isEnd)
        {
            _banRequests.Remove(key);
            request.Result.TrySetResult(request.Bans);
        }
        else request.Bans.Add(new(m[2], m[3].Split('!')[0], long.TryParse(m[4], out var time) && time is > 0 and < 32503680000 ? DateTimeOffset.FromUnixTimeSeconds(time).LocalDateTime : null));
        return true;
    }

    private void FailBanRequest(string channel, string reason)
    {
        if (_banRequests.Remove(Features.Fold(channel), out var request)) request.Result.TrySetException(new IOException(reason));
    }

    private void ResetModeration()
    {
        foreach (var (_, result) in _banRequests.Values) result.TrySetException(new IOException(T("Die Verbindung wurde getrennt.")));
        _banRequests.Clear();
        _recentLines.Clear();
        _recentJoins.Clear();
        _splitNicks.Clear();
    }

    private void GuardAgainstFlood(IrcMessage m)
    {
        if (!m.IsFromUser || Find(m[0].TrimStart([.. Features.PrefixSymbols])) is not { Kind: ConversationKind.Channel } channel || FindGuard?.Invoke(channel.Name) is not { StopsFlood: true } guard) return;
        // Wer einen Rang hat, darf schnell schreiben.
        if (IsMe(m.Nick) || channel.FindUser(m.Nick!) is not { Modes.Length: 0 } user || !IsOperator(channel)) return;

        // Ein Wechsel des Nicks setzt die Zählung nicht zurück.
        var key = (Features.Fold(channel.Name), UserHost(m));
        if (_recentLines.Count > 5000) _recentLines.Clear();
        if (!_recentLines.TryGetValue(key, out var times)) _recentLines[key] = times = new();
        if (!IsTooMany(times, guard.FloodLines, guard.FloodSeconds)) return;

        var host = UserHost(m).Split('@') is [_, { Length: > 0 } name] ? name : null;
        if (guard.BansFlooders && host is not null)
        {
            Post($"MODE {channel.Name} +b *!*@{host}");
            After(guard.BanMinutes, channel, $"MODE {channel.Name} -b *!*@{host}", T("Der Bann von *!*@{0} besteht weiter, weil du kein Operator mehr bist.", host));
        }
        Post($"KICK {channel.Name} {user.Nick} :Flood");
        Info(channel, T("Schutz: {0} hat {1} Zeilen in {2} Sekunden geschrieben und fliegt raus", user.Nick, guard.FloodLines, guard.FloodSeconds)
            + (guard.BansFlooders && host is not null ? T(", Bann für {0}.", Minutes(guard.BanMinutes)) : "."));
    }

    private void GuardAgainstJoins(Conversation channel, string nick)
    {
        if (_splitNicks.Remove(Features.Fold(nick)) || FindGuard?.Invoke(channel.Name) is not { StopsJoinWaves: true } guard || !IsOperator(channel)) return;
        var key = Features.Fold(channel.Name);
        if (_lockedChannels.Contains(key) || ChannelModes.Parse(channel.Modes, Features).Flags.Contains('i')) return;
        if (!_recentJoins.TryGetValue(key, out var times)) _recentJoins[key] = times = new();
        if (!IsTooMany(times, guard.Joins, guard.JoinSeconds)) return;

        _lockedChannels.Add(key);
        Post($"MODE {channel.Name} +i");
        Info(channel, T("Schutz: {0} Beitritte in {1} Sekunden. Der Channel ist für {2} nur für Eingeladene offen.", guard.Joins, guard.JoinSeconds, Minutes(guard.LockMinutes)));
        After(guard.LockMinutes, channel, $"MODE {channel.Name} -i", T("Der Channel bleibt nur für Eingeladene offen, weil du kein Operator mehr bist."), () => _lockedChannels.Remove(key));
    }

    private static string Minutes(int count) => N(count, "eine Minute", "{0} Minuten");

    /// <summary>Zählt ein Ereignis und fängt nach dem Auslösen von vorn an.</summary>
    private static bool IsTooMany(Queue<DateTime> times, int count, int seconds)
    {
        var now = DateTime.UtcNow;
        while (times.TryPeek(out var first) && now - first > TimeSpan.FromSeconds(seconds)) times.Dequeue();
        times.Enqueue(now);
        if (times.Count < count) return false;
        times.Clear();
        return true;
    }

    private void RememberSplit(string nick, string reason)
    {
        if (NetsplitPattern().IsMatch(reason)) _splitNicks.Add(Features.Fold(nick));
    }

    private async void After(int minutes, Conversation channel, string undo, string failure, Action? first = null)
    {
        try { await Task.Delay(GuardMinute * minutes, _stop.Token); }
        catch (OperationCanceledException) { return; }
        first?.Invoke();
        if (IsOperator(channel)) Post(undo);
        else if (Conversations.Contains(channel)) Info(channel, failure);
    }
}

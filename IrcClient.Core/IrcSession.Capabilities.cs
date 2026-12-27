namespace IrcClient.Core;

/// <summary>
/// Aushandlung der IRCv3-Erweiterungen (Capability Negotiation 302). Angefordert wird nur, was der Server anbietet.
/// Server ohne IRCv3 antworten nicht oder kennen CAP nicht, dann bleibt alles bei RFC 2812.
/// </summary>
public sealed partial class IrcSession
{
    private static readonly string[] WantedCapabilities =
    [
        "message-tags", "server-time", "batch", "labeled-response", "echo-message",
        "account-notify", "account-tag", "extended-join", "away-notify", "chghost", "setname", "invite-notify",
        "multi-prefix", "userhost-in-names", "standard-replies", "draft/message-redaction", History, ReadMarker,
    ];

    private readonly Dictionary<string, string> _offered = new(StringComparer.Ordinal);
    private readonly HashSet<string> _enabled = new(StringComparer.Ordinal);
    private int _openRequests;
    private bool _negotiating;

    /// <summary>Die vom Server bestätigten Erweiterungen.</summary>
    public IReadOnlyCollection<string> Capabilities => _enabled;

    internal bool Has(string capability) => _enabled.Contains(capability);

    /// <summary>Gemerkte Vorgaben für verschlüsselte Verbindungen (IRCv3 sts).</summary>
    public StsPolicies StrictTransport { get; set; } = new();
    private bool _upgrading;

    /// <summary>Die Verbindung wird sofort verschlüsselt neu aufgebaut.</summary>
    private sealed class TransportUpgrade : IOException;

    /// <summary>Eine gemerkte Vorgabe gilt schon vor dem ersten Byte.</summary>
    private void ApplyStoredTransport()
    {
        if (!_options.UseTls && StrictTransport.Find(_options.Host) is { } policy) _options = _options with { UseTls = true, Port = policy.Port };
    }

    private void CheckStrictTransport()
    {
        if (!_offered.TryGetValue("sts", out var value)) return;
        var fields = value.Split(',').Select(f => f.Split('=', 2)).Where(f => f.Length == 2).ToDictionary(f => f[0], f => f[1]);
        if (_options.UseTls)
        {
            if (fields.TryGetValue("duration", out var duration) && long.TryParse(duration, out var seconds))
                StrictTransport.Remember(_options.Host, _options.Port, seconds);
        }
        else if (fields.TryGetValue("port", out var text) && int.TryParse(text, out var port) && port is > 0 and < 65536)
        {
            Status.Add(new(LineKind.Info, "", T("Der Server verlangt Verschlüsselung, Neuaufbau mit TLS auf Port {0}.", port)));
            _options = _options with { UseTls = true, Port = port };
            _upgrading = true;
            throw new TransportUpgrade();
        }
    }

    private async Task StartNegotiationAsync()
    {
        _offered.Clear();
        _enabled.Clear();
        _openRequests = 0;
        _negotiating = true;
        await SendAsync("CAP LS 302", true);
    }

    private async Task OnCapabilityAsync(IrcMessage m)
    {
        ReadServerClock(m);
        if (m.Prefix is ZncName or CompatibleBouncer) (_isZnc, _isOwnBouncer) = (true, m.Prefix == CompatibleBouncer);
        var names = m.Last.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        switch (m[1].ToUpperInvariant())
        {
            case "LS":
                Offer(names);
                // Ein Stern kündigt weitere Zeilen an.
                if (m.Parameters.Count > 3 && m[2] == "*") return;
                if (_negotiating) await RequestAsync(_offered.Keys);
                break;
            case "NEW":
                Offer(names);
                await RequestAsync(names.Select(n => n.Split('=', 2)[0]));
                break;
            case "DEL":
                foreach (var name in names)
                {
                    _offered.Remove(name);
                    _enabled.Remove(name);
                }
                break;
            case "ACK":
                foreach (var name in names)
                    if (name.StartsWith('-')) _enabled.Remove(name[1..]);
                    else _enabled.Add(name);
                await AnsweredAsync(names);
                break;
            case "NAK":
                await AnsweredAsync(names);
                break;
        }
    }

    private void Offer(IEnumerable<string> names)
    {
        foreach (var name in names)
        {
            var parts = name.Split('=', 2);
            _offered[parts[0]] = parts.Length > 1 ? parts[1] : "";
        }
    }

    private async Task RequestAsync(IEnumerable<string> offered)
    {
        var available = offered.ToHashSet(StringComparer.Ordinal);
        var wanted = WantedCapabilities.Where(c => available.Contains(c) && !_enabled.Contains(c)).ToList();

        if (_negotiating) CheckStrictTransport();

        if (_negotiating && _sasl == SaslState.Wanted)
        {
            if (!available.Contains("sasl"))
            {
                _sasl = SaslState.None;
                Info(Status, T("Der Server bietet kein SASL an."));
            }
            else if (_offered["sasl"] is { Length: > 0 } mechanisms && !mechanisms.Split(',').Contains(Mechanism))
            {
                _sasl = SaslState.None;
                Info(Status, T("Der Server bietet SASL {0} nicht an.", Mechanism));
            }
            else
            {
                _sasl = SaslState.Requested;
                _openRequests++;
                // Einzeln, damit ein abgelehntes SASL nicht alles andere mitreißt.
                await SendAsync("CAP REQ :sasl", true);
            }
        }

        if (wanted.Count > 0)
        {
            _openRequests++;
            await SendAsync($"CAP REQ :{string.Join(' ', wanted)}", true);
        }
        if (_negotiating && _openRequests == 0) await EndNegotiationAsync();
    }

    private async Task AnsweredAsync(string[] names)
    {
        if (_openRequests > 0) _openRequests--;
        if (_sasl == SaslState.Requested && names.Contains("sasl"))
        {
            if (Has("sasl"))
            {
                await StartSaslAsync();
                return;
            }
            _sasl = SaslState.None;
            Info(Status, T("Der Server bietet kein SASL an."));
        }
        // Mit SASL beendet erst die Anmeldung die Aushandlung.
        if (_negotiating && _openRequests == 0 && _sasl != SaslState.Running) await EndNegotiationAsync();
    }

    private async Task EndNegotiationAsync()
    {
        _negotiating = false;
        if (!_registered) await SendAsync("CAP END", true);
    }
}

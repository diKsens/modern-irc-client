namespace IrcClient.Core;

/// <summary>Anmeldung bei Diensten und eigene Regeln nach dem Verbinden.</summary>
public sealed partial class IrcSession
{
    /// <summary>In Tests kürzer.</summary>
    internal TimeSpan RuleSecond { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Führt die Regeln aus und betritt die Channels. Läuft neben dem Lesen her, sonst bliebe während einer Pause auch das PING des Servers liegen.
    /// </summary>
    private async Task StartOnNetworkAsync()
    {
        var connection = _connection;
        try
        {
            if (_sasl is not (SaslState.Succeeded or SaslState.Failed)) _sasl = SaslState.None;
            _negotiating = false;
            if (_sasl == SaslState.None && !string.IsNullOrEmpty(_options.AccountPassword)) WarnWithoutLoginRule();
            if (!await RunRulesAsync(afterJoin: false, connection)) return;

            var open = Conversations.Where(c => c is { Kind: ConversationKind.Channel, IsJoined: false }).ToList();
            foreach (var channel in open) Post($"JOIN {channel.Name} {channel.Key}".TrimEnd());
            foreach (var name in _options.Channels.Where(n => !_channelsJoinedOnce && Find(n) is null)) Post($"JOIN {name}");
            _channelsJoinedOnce = true;
            QueryFriends();
            RaiseScriptEvent(ScriptEvent.Connect, Status, Nick, "");

            await RunRulesAsync(afterJoin: true, connection);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException) { } // Das Lesen meldet die Trennung.
    }

    /// <returns>Ob die Verbindung noch dieselbe ist.</returns>
    private async Task<bool> RunRulesAsync(bool afterJoin, IrcConnection? connection)
    {
        foreach (var rule in _options.Rules.Where(r => r.Enabled && r.AfterJoin == afterJoin).ToList())
        {
            // Schon per SASL angemeldet, oder der Server hat das Passwort gerade abgelehnt.
            if (rule.NeedsPassword && _sasl is SaslState.Succeeded or SaslState.Failed) continue;
            if (await RunRuleAsync(rule) && rule.WaitSeconds > 0) await Task.Delay(rule.WaitSeconds * RuleSecond, _stop.Token);
            if (_connection != connection || !_registered) return false;
        }
        return true;
    }

    /// <returns>Ob die Regel ausgeführt wurde.</returns>
    private async Task<bool> RunRuleAsync(ConnectRule rule)
    {
        var title = rule.Name.Length > 0 ? rule.Name : rule.Target.Length > 0 ? rule.Target : rule.Text;
        if (rule.Check() is { } error)
        {
            Status.AddError(T("Regel „{0}“: {1}", title, error));
            return false;
        }
        if (rule.NeedsPassword && string.IsNullOrEmpty(_options.AccountPassword))
        {
            Info(Status, T("Regel „{0}“ übersprungen, weil kein Passwort eingegeben oder gespeichert ist.", title));
            return false;
        }

        try
        {
            string Fill(string text) => ConnectRule.Expand(text, Nick, _options.Account, _options.AccountPassword ?? "");
            // Der Text steht nie im Fenster, er kann ein Passwort enthalten.
            if (rule.Target.Length > 0)
            {
                await SendAsync($"PRIVMSG {rule.Target} :{Fill(rule.Text)}", rule.NeedsPassword);
                Info(Status, T("Regel „{0}“: Nachricht an {1} gesendet.", title, rule.Target));
            }
            else if (rule.RawLine is { } line)
            {
                await SendAsync(Fill(line), rule.NeedsPassword);
                Info(Status, T("Regel „{0}“ ausgeführt.", title));
            }
            else await RunCommandAsync(Status, Fill(rule.Text)[1..], fromScript: true);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            Status.AddError(T("Regel „{0}“: {1}", title, ex.Message));
            return false;
        }
    }

    private bool WarnWithoutLoginRule()
    {
        if (_options.Rules.Any(r => r is { Enabled: true, NeedsPassword: true })) return false;
        Status.AddError((_options.UseSasl ? T("Nicht angemeldet: SASL geht hier nicht") : T("Nicht angemeldet: SASL ist aus"))
            + T(", und kein Dienst ist eingerichtet. Füge im Verbindungsdialog unter „Nach dem Verbinden“ einen hinzu, z. B. NickServ oder Q."));
        return true;
    }

    /// <summary>Übernimmt geänderte Regeln, ohne sie auszuführen. Sie gelten ab dem nächsten Verbinden.</summary>
    public void UpdateRules(string account, IReadOnlyList<ConnectRule> rules) => _options = _options with { Account = account, Rules = rules };

    /// <summary>Meldet eine schon bestehende Verbindung bei den eingerichteten Diensten an. Beim nächsten Reconnect gelten dieselben Angaben.</summary>
    public async Task LogInAsync(string password)
    {
        _options = _options with { AccountPassword = password };
        if (!_registered || WarnWithoutLoginRule()) return;
        foreach (var rule in _options.Rules.Where(r => r is { Enabled: true, NeedsPassword: true }).ToList()) await RunRuleAsync(rule);
    }

    /// <summary>
    /// Nachrichten an Dienste enthalten oft ein Passwort. Die Form nick@server gibt es nur für Dienste, Namen wie Q kennt der Client aus den Regeln.
    /// Mit * beginnen die Befehlsziele eines Bouncers wie "*bouncer" oder "*status", ein Nick kann so nicht heißen.
    /// </summary>
    private bool IsService(string nick)
    {
        var name = nick.Split('@')[0];
        return name.Length > 0 && (name[0] == '*' || name.Length < nick.Length || name.EndsWith("Serv", StringComparison.OrdinalIgnoreCase)
            || _options.Rules.Any(r => r.NeedsPassword && r.Target.Length > 0 && Features.Same(r.Target.Split('@')[0], name)));
    }
}

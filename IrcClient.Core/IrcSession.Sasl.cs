using System.Text;

namespace IrcClient.Core;

/// <summary>
/// Anmeldung per SASL PLAIN, bevor der Server die Verbindung freigibt. So ist der Nutzer schon angemeldet, wenn er Channels betritt.
/// Kann der Server kein SASL, melden die Regeln des Netzes den Nutzer bei Diensten wie NickServ oder Q an, siehe <see cref="ConnectRule"/>.
/// </summary>
public sealed partial class IrcSession
{
    private const int SaslChunk = 400;

    private enum SaslState { None, Wanted, Requested, Running, Succeeded, Failed }

    private SaslState _sasl;

    /// <summary>So lange darf die Anmeldung dauern, danach geht es ohne SASL weiter.</summary>
    internal TimeSpan SaslWait { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>Mit Client-Zertifikat und ohne Passwort weist das Zertifikat den Nutzer aus (SASL EXTERNAL).</summary>
    private bool UsesExternal => _options.UseTls && _options.ClientCertificate.Length > 0 && string.IsNullOrEmpty(_options.AccountPassword);

    private string AccountName => _options.Account.Length > 0 ? _options.Account : _options.Nick;

    internal async Task RegisterAsync()
    {
        _sasl = SaslState.None;
        _nickAttempts = 0;
        if (!string.IsNullOrEmpty(_options.ServerPassword)) await SendAsync($"PASS :{_options.ServerPassword}", true);
        ResetPlayback();
        ResetTagged();
        if (_options.UseSasl && (!string.IsNullOrEmpty(_options.AccountPassword) || UsesExternal)) _sasl = SaslState.Wanted;
        await StartNegotiationAsync();
        await SendAsync($"NICK {Nick}", true);
        await SendAsync($"USER {UserName(_options.Nick)} 0 * :{_options.Nick}", true);
    }

    private string Mechanism => UsesExternal ? "EXTERNAL" : "PLAIN";

    private async Task StartSaslAsync()
    {
        _sasl = SaslState.Running;
        _ = LimitSaslAsync(_connection);
        await SendAsync($"AUTHENTICATE {Mechanism}", true);
    }

    private async Task OnAuthenticateAsync(IrcMessage m)
    {
        if (_sasl != SaslState.Running || m[0] != "+") return;
        // Bei EXTERNAL nennt der Client höchstens das Konto, "+" heißt: das zum Zertifikat gehörende.
        var secret = !UsesExternal ? Convert.ToBase64String(Encoding.UTF8.GetBytes($"\0{AccountName}\0{_options.AccountPassword}"))
            : _options.Account.Length > 0 ? Convert.ToBase64String(Encoding.UTF8.GetBytes(_options.Account)) : "+";
        for (var i = 0; i < secret.Length; i += SaslChunk) await SendAsync($"AUTHENTICATE {secret.Substring(i, Math.Min(SaslChunk, secret.Length - i))}", true);
        // Ein voller letzter Block hieße sonst, dass noch etwas folgt.
        if (secret != "+" && secret.Length % SaslChunk == 0) await SendAsync("AUTHENTICATE +", true);
    }

    /// <returns>Ob die Zeile zur Anmeldung gehört und damit erledigt ist.</returns>
    private async Task<bool> OnSaslReplyAsync(IrcMessage m)
    {
        switch (m.Command)
        {
            case "900" or "901" or "908": return true;
            // Sehr alte Server kennen CAP nicht und fahren einfach mit der Verbindung fort.
            case "421" when !_registered && m[1] == "CAP":
                _sasl = SaslState.None;
                _negotiating = false;
                return true;
            case "903" or "907" when _sasl == SaslState.Running:
                await EndSaslAsync(SaslState.Succeeded, T("Angemeldet als {0} (SASL).", AccountName));
                return true;
            case "902" or "904" or "905" or "906" when _sasl == SaslState.Running:
                Status.Add(new(LineKind.Error, "", T("SASL-Anmeldung als {0} abgelehnt: {1}", AccountName, m.Last)));
                await EndSaslAsync(SaslState.Failed, "");
                return true;
            default: return m.Command is "902" or "903" or "904" or "905" or "906" or "907";
        }
    }

    private async Task EndSaslAsync(SaslState state, string info)
    {
        _sasl = state;
        if (info.Length > 0) Info(Status, info);
        await EndNegotiationAsync();
    }

    /// <summary>Ohne CAP END gibt der Server die Verbindung nie frei, auch wenn sein Anmeldedienst gerade ausgefallen ist.</summary>
    private async Task LimitSaslAsync(IrcConnection? connection)
    {
        await Task.Delay(SaslWait);
        if (_sasl != SaslState.Running || _connection != connection) return;
        try { await EndSaslAsync(SaslState.None, T("Der Server hat auf die SASL-Anmeldung nicht geantwortet.")); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or OperationCanceledException or ObjectDisposedException) { }
    }
}

namespace IrcClient.Core;

/// <summary>Verwaltung bei den Diensten des Netzes: NickServ und ChanServ, im QuakeNet Q.</summary>
public sealed partial class IrcSession
{
    /// <summary>Passwörter, die über die Oberfläche an einen Dienst gingen. Sie dürfen in keiner Antwort stehen bleiben.</summary>
    private readonly HashSet<string> _serviceSecrets = [];

    /// <summary>Ein Dienst hat geantwortet, mit seinem Namen und dem Text ohne Formatierung.</summary>
    public event Action<string, string>? ServiceReplied;

    public bool IsQuakeNet => Features.Network?.Equals("QuakeNet", StringComparison.OrdinalIgnoreCase) == true
        || _options.Host.EndsWith(".quakenet.org", StringComparison.OrdinalIgnoreCase);

    /// <summary>Die Seiten für die Dienste, die zu diesem Netz passen.</summary>
    public IReadOnlyList<ServicePage> ServicePages() => IsQuakeNet
        ? [ServiceCatalog.QAccount(), ServiceCatalog.QChannel()]
        : [ServiceCatalog.NickServ(), ServiceCatalog.ChanServ()];

    /// <summary>Der Kontoname, mit dem sich der Nutzer bei den Diensten vermutlich anmeldet.</summary>
    public string ServiceAccount
    {
        get
        {
            // Beim Bouncer steht dort dessen Anmeldung, „nutzer/netz“.
            var account = _options.Account.Contains('/') ? "" : _options.Account;
            return account.Length > 0 ? account : Nick;
        }
    }

    /// <summary>
    /// Ob sich ein neues Kontopasswort auch im Client eintragen lässt. Über einen Bouncer ist das Passwort des Clients
    /// das des Bouncers und bleibt, wie es ist.
    /// </summary>
    public bool OwnsAccountPassword => !_isZnc && !_options.Account.Contains('/');

    /// <summary>Gilt ab dem nächsten Verbinden.</summary>
    public void ChangeAccountPassword(string password)
    {
        if (OwnsAccountPassword) _options = _options with { AccountPassword = password };
    }

    /// <summary>Schickt einen Befehl an einen Dienst. Der Text erscheint in keinem Fenster.</summary>
    /// <param name="secrets">Die Passwörter darin.</param>
    /// <exception cref="IOException">Nicht verbunden oder zu lang.</exception>
    public async Task AskServiceAsync(string target, string command, IEnumerable<string> secrets)
    {
        if (!_registered) throw new IOException(T("Nicht verbunden."));
        if (System.Text.Encoding.UTF8.GetByteCount(command) > TextBudget("PRIVMSG", target)) throw new IOException(T("Das ist zu lang."));
        // Kurze Stücke würden auch harmlose Wörter der Antworten treffen.
        _serviceSecrets.UnionWith(secrets.Where(s => s.Length >= 4));
        try { await SendAsync($"PRIVMSG {target} :{command}"); }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or OperationCanceledException or ObjectDisposedException)
        {
            throw new IOException(ex.Message, ex);
        }
    }

    private bool IsServiceReplier(string nick) => IsQuakeNet ? Features.Same(nick, "Q") : Features.Same(nick, "NickServ") || Features.Same(nick, "ChanServ");

    private string HideSecrets(string text) => _serviceSecrets.Aggregate(text, (current, secret) => current.Replace(secret, "••••", StringComparison.Ordinal));
}

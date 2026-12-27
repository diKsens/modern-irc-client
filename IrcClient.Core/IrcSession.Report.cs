using System.Text;

namespace IrcClient.Core;

public sealed partial class IrcSession
{
    /// <summary>Netze, deren Name im Fehlerbericht stehen darf. Alle anderen Adressen können auf den Nutzer schließen lassen.</summary>
    private static readonly string[] PublicHosts = ["irc.libera.chat", "irc.hackint.org", "irc.oftc.net", "irc.rizon.net", "irc.quakenet.org"];
    private static int _sessionCount;

    private readonly int _number = Interlocked.Increment(ref _sessionCount);
    private string _serverSoftware = "";

    private string ReportName => T("Netz {0}", _number);

    private void Note(string what) => ProblemLog.Note($"{ReportName}: {what}");

    /// <summary>Numerics von 400 bis 599 und 904 bis 906 melden Fehler. Nur die Zahl wird gemerkt, der Rest der Zeile kann Nicks und Text enthalten.</summary>
    private void NoteNumeric(IrcMessage m)
    {
        if (m.Command is ['4' or '5', >= '0' and <= '9', >= '0' and <= '9'] or "904" or "905" or "906") Note(T("Der Server meldet {0}", m.Command));
    }

    private void NoteServerSoftware(string version) =>
        _serverSoftware = string.Concat(version.Where(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' or '+' or '(' or ')').Take(40));

    /// <summary>Der Abschnitt dieses Netzes im Fehlerbericht, ohne Nick, Channelnamen, Konto und Passwörter.</summary>
    public string DescribeForReport()
    {
        var known = PublicHosts.Contains(_options.Host, StringComparer.OrdinalIgnoreCase);
        var text = new StringBuilder($"{ReportName}: {(known ? _options.Host.ToLowerInvariant() : T("eigene Adresse"))}, Port {_options.Port}, ");
        text.Append(_options.UseTls ? "TLS" : T("unverschlüsselt"));
        text.Append(", ").Append(State switch { SessionState.Connected => T("verbunden"), SessionState.Connecting => T("verbindet"), _ => T("getrennt") });
        if (_options.AccountPassword is not null) text.Append(_options.UseSasl ? T(", mit Konto und SASL") : T(", mit Konto ohne SASL"));
        if (_options.ClientCertificate.Length > 0) text.Append(T(", mit Client-Zertifikat"));
        if (_isOwnBouncer) text.Append(T(", kompatibler Bouncer"));
        else if (_isZnc) text.Append(", ZNC");
        if (_serverSoftware.Length > 0) text.Append(T(", Serverprogramm {0}", _serverSoftware));
        if (_enabled.Count > 0) text.Append(T(", IRCv3: {0}", string.Join(' ', _enabled.Order(StringComparer.Ordinal))));
        var channels = Conversations.Where(c => c.Kind == ConversationKind.Channel).ToList();
        text.Append("\n  ").Append(T("Channels: {0}, private Chats: {1}, Nutzer in Channels: {2}, Zeilen im Speicher: {3}",
            channels.Count, Conversations.Count(c => c.Kind == ConversationKind.Query), channels.Sum(c => c.Users.Count), Conversations.Sum(c => c.Lines.Count)));
        return text.ToString();
    }
}

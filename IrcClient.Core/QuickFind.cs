namespace IrcClient.Core;

/// <summary>Ein Befehl für den Schnellzugriff.</summary>
public sealed record CommandInfo(string Name, string Usage, string Description);

/// <summary>Bewertet Treffer im Schnellzugriff und kennt die eingebauten Befehle.</summary>
public static class QuickFind
{
    public static IReadOnlyList<CommandInfo> Commands { get; } =
    [
        new("join", T("#channel [Schlüssel]"), T("Channel betreten")),
        new("part", T("[#channel] [Grund]"), T("Channel verlassen")),
        new("topic", "[Text]", T("Thema anzeigen oder ändern, : löscht es")),
        new("list", "[Filter]", T("Liste aller Channels")),
        new("invite", "nick", T("In den Channel einladen")),
        new("names", "[#channel]", T("Wer in einem Channel ist")),
        new("msg", T("nick Text"), T("Private Nachricht senden")),
        new("query", T("nick [Text]"), T("Privaten Chat öffnen")),
        new("me", T("Text"), T("Aktion schreiben")),
        new("notice", T("nick Text"), T("Notice senden")),
        new("slap", "nick", T("Mit der Forelle schlagen")),
        new("nick", "name", T("Eigenen Nick ändern")),
        new("whois", "nick", T("Informationen über einen Nutzer")),
        new("whowas", "nick", T("Wer zuletzt diesen Nick hatte")),
        new("who", "[Maske]", T("Nutzer im Channel oder nach Maske suchen")),
        new("userhost", "nick", T("Benutzername und Host anzeigen")),
        new("away", "[Grund]", T("Abwesend melden oder zurückmelden")),
        new("ignore", "[nick]", T("Nutzer ignorieren")),
        new("unignore", "nick", T("Nutzer nicht mehr ignorieren")),
        new("notify", "[nick]", T("Freundesliste ändern")),
        new("ctcp", T("nick BEFEHL"), T("CTCP-Anfrage senden")),
        new("ping", "nick", T("Antwortzeit messen")),
        new("dcc", T("send nick Datei"), T("Datei direkt senden")),
        new("op", "nick", T("Operator machen")),
        new("deop", "nick", T("Operator entziehen")),
        new("voice", "nick", T("Voice geben")),
        new("devoice", "nick", T("Voice entziehen")),
        new("kick", T("nick [Grund]"), T("Aus dem Channel werfen")),
        new("ban", "nick", T("Aus dem Channel bannen")),
        new("unban", "maske", T("Bann aufheben")),
        new("bans", "", T("Bannliste anzeigen")),
        new("mode", "…", T("Modi anzeigen oder ändern")),
        new("ns", T("Text"), T("Nachricht an NickServ")),
        new("cs", T("Text"), T("Nachricht an ChanServ")),
        new("motd", "", T("Begrüßung des Servers anzeigen")),
        new("lusers", "", T("Größe des Netzes anzeigen")),
        new("version", "[Server]", T("Software des Servers anzeigen")),
        new("time", "[Server]", T("Uhrzeit des Servers anzeigen")),
        new("admin", "[Server]", T("Betreiber des Servers anzeigen")),
        new("info", "[Server]", T("Informationen zur Serversoftware")),
        new("links", "", T("Verbundene Server anzeigen")),
        new("stats", "[Buchstabe]", T("Serverstatistik anzeigen")),
        new("trace", "[Ziel]", T("Weg durch das Netz anzeigen")),
        new("servlist", "", T("Dienste im Netz anzeigen")),
        new("squery", T("Dienst Text"), T("Nachricht an einen Dienst")),
        new("oper", T("Name Passwort"), T("Als Netzbetreiber anmelden")),
        new("raw", T("Zeile"), T("Zeile unverändert an den Server senden")),
        new("clear", "", T("Verlauf leeren")),
        new("close", "", T("Fenster schließen")),
        new("quit", "[Grund]", T("Verbindung trennen")),
        new("help", "", T("Alle Befehle zeigen")),
    ];

    /// <summary>Je höher, desto besser. 0 heißt kein Treffer.</summary>
    public static int Score(string query, string text)
    {
        if (query.Length == 0) return 1;
        var core = text.TrimStart('#', '&', '+', '!', '=', '/');
        if (core.Equals(query, StringComparison.OrdinalIgnoreCase) || text.Equals(query, StringComparison.OrdinalIgnoreCase)) return 100;
        if (core.StartsWith(query, StringComparison.OrdinalIgnoreCase) || text.StartsWith(query, StringComparison.OrdinalIgnoreCase)) return 80;
        var at = text.IndexOf(query, StringComparison.OrdinalIgnoreCase);
        if (at > 0) return char.IsLetterOrDigit(text[at - 1]) ? 40 : 60;

        // Buchstaben in der richtigen Reihenfolge, z. B. "mic" für "modern-irc-client".
        var next = 0;
        foreach (var c in text)
            if (next < query.Length && char.ToUpperInvariant(c) == char.ToUpperInvariant(query[next])) next++;
        return query.Length > 1 && next == query.Length ? 20 : 0;
    }
}

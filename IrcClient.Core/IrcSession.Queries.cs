using System.Text.RegularExpressions;

namespace IrcClient.Core;

/// <summary>Abfragen an den Server und Befehle für Netzbetreiber aus RFC 2812, dazu lesbare Antworten auf Deutsch.</summary>
public sealed partial class IrcSession
{
    /// <summary>Wo eine Abfrage eingegeben wurde. Dort erscheint auch die Antwort, alles Ungefragte steht im Statusfenster.</summary>
    private readonly Dictionary<string, Conversation> _askedIn = [];

    /// <returns>Ob es ein solcher Befehl ist.</returns>
    private async Task<bool> TryServerCommandAsync(Conversation here, string command, string rest)
    {
        var (first, afterFirst) = Cut(rest);
        var line = command switch
        {
            "who" => $"WHO {(rest.Length > 0 ? rest : ChannelOf(here))}",
            "whowas" => $"WHOWAS {Needed("/whowas nick")}",
            "motd" or "lusers" or "version" or "time" or "admin" or "info" or "links" or "stats" or "trace" or "servlist" or "users" => $"{command.ToUpperInvariant()} {rest}",
            // Der RFC erlaubt bis zu fünf Nicks auf einmal.
            "userhost" => $"USERHOST {Needed(T("/userhost nick …"))}",
            "squery" => Text("SQUERY", T("/squery Dienst Text")),
            "summon" => $"SUMMON {Needed(T("/summon Benutzer [Server]"))}",
            "oper" => afterFirst.Length > 0 ? $"OPER {rest}" : throw new ArgumentException(T("So geht es: /oper Name Passwort")),
            "kill" => Text("KILL", T("/kill nick Grund")),
            "wallops" => $"WALLOPS :{Needed(T("/wallops Text"))}",
            "squit" => Text("SQUIT", T("/squit Server Grund")),
            "connect" => afterFirst.Length > 0 ? $"CONNECT {rest}" : throw new ArgumentException(T("So geht es: /connect Server Port [entfernter Server]. Das verbindet zwei Server und braucht Betreiberrechte.")),
            "rehash" => "REHASH",
            // Ein Tippfehler soll keinen Server beenden.
            "die" or "restart" => first == "wirklich" ? command.ToUpperInvariant() : throw new ArgumentException(T("Das trifft den ganzen Server. Wenn du das willst: /{0} wirklich", command)),
            _ => null,
        };
        if (line is null) return false;
        _askedIn[command] = here;
        await SendAsync(line.TrimEnd());
        return true;

        string Needed(string usage)
        {
            Require(rest, usage);
            return rest;
        }

        string Text(string name, string usage)
        {
            Require(afterFirst, usage);
            return $"{name} {first} :{afterFirst}";
        }
    }

    /// <returns>Ob die Antwort hier behandelt wurde.</returns>
    private bool OnQueryReply(IrcMessage m)
    {
        var (command, text) = m.Command switch
        {
            "002" or "003" => ("", m.Last),
            "004" => ("", T("Server {0}, Software {1}", m[1], m[2])),

            "221" => ("mode", T("Deine Modi: {0}", m[1])),
            "305" => ("away", T("Du giltst nicht mehr als abwesend.")),
            "306" => ("away", T("Du giltst jetzt als abwesend.")),
            "325" => ("mode", T("{0} gehört {1}.", m[1], m[2])),
            "346" => ("mode", T("{0}: Ausnahme von der Einladungspflicht für {1}", m[1], m[2])),
            "347" => ("mode", T("{0}: Ende der Einladungsliste", m[1])),
            "348" => ("mode", T("{0}: Ausnahme vom Bann für {1}", m[1], m[2])),
            "349" => ("mode", T("{0}: Ende der Ausnahmeliste", m[1])),

            "352" => ("who", DescribeUser(m)),
            "315" => ("who", T("Ende von /who {0}", m[1])),
            "314" => ("whowas", T("{0} war {1}@{2} ({3})", m[1], m[2], m[3], m.Last)),
            "369" => ("whowas", T("Ende von /whowas {0}", m[1])),
            "302" => ("userhost", DescribeHosts(m.Last)),

            "375" => ("motd", T("Begrüßung des Servers:")),
            "372" => ("motd", m.Last.StartsWith("- ") ? m.Last[2..] : m.Last.TrimStart('-')),
            "376" => ("motd", T("Ende der Begrüßung")),
            "422" => ("motd", T("Der Server hat keine Begrüßung hinterlegt.")),

            "251" => ("lusers", DescribeTotals(m.Last)),
            "252" => ("lusers", T("Netzbetreiber online: {0}", m[1])),
            "253" => ("lusers", T("Noch nicht angemeldete Verbindungen: {0}", m[1])),
            "254" => ("lusers", T("Channels: {0}", m[1])),
            "255" => ("lusers", LocalTotals().Match(m.Last) is { Success: true } local ? T("Auf diesem Server: {0} Nutzer, {1} verbundene Server", local.Groups[1], local.Groups[2]) : m.Last),

            "265" or "266" when CurrentTotals().Match(m.Last) is { Success: true } now => ("lusers", T("{0} gerade {1} Nutzer, höchstens waren es {2}", (m.Command == "265" ? T("Auf diesem Server") : T("Im Netz")), now.Groups[1], now.Groups[2])),
            "250" => ("lusers", m.Last),

            "351" => ("version", T("{0} läuft mit {1}{2}", m[2], m[1].TrimEnd('.'), (m.Last.Length > 0 ? $" ({m.Last})" : ""))),
            "391" => ("time", T("Zeit auf {0}: {1}", m[1], m.Last)),
            "256" => ("admin", T("Betreiber von {0}:", (m.Parameters.Count > 2 ? m[1] : T("diesem Server")))),
            "257" or "258" or "259" => ("admin", m.Last),
            "371" => ("info", m.Last),
            "374" => ("info", T("Ende von /info")),
            "364" => ("links", T("{0} hängt an {1} (Abstand {2})", m[1], m[2], string.Join(", ", m.Last.Split(' ', 2)))),
            "365" => ("links", T("Ende der Serverliste")),
            "219" => ("stats", T("Ende von /stats {0}", m[1])),
            "242" => ("stats", UpTime().Match(m.Last) is { Success: true } up ? T("Der Server läuft seit {0} Tagen, {1} Stunden", up.Groups[1], up.Groups[2]) : m.Last),
            "262" => ("trace", T("Ende von /trace")),
            "234" => ("servlist", T("{0} auf {1}: {2}", m[1], m[2], m.Last)),
            "235" => ("servlist", T("Ende der Dienstliste")),
            "392" => ("users", T("Auf dem Serverrechner angemeldet:")),
            "393" => ("users", m.Last),
            "394" => ("users", T("Ende von /users")),
            "395" => ("users", T("Auf dem Serverrechner ist niemand angemeldet.")),
            "342" => ("summon", T("{0} wird gerufen.", m[1])),

            "381" => ("oper", T("Du bist jetzt Netzbetreiber.")),
            "382" => ("rehash", T("Der Server liest {0} neu ein.", m[1])),
            "263" => ("", T("Der Server ist für {0} gerade zu beschäftigt. Versuch es später noch einmal.", m[1])),

            // Statistik und Verbindungsspuren sind Rohdaten für Betreiber.
            ['2', '0', _] or "210" or "261" => ("trace", string.Join(' ', m.Parameters.Skip(1))),
            ['2', '1' or '4', _] => ("stats", string.Join(' ', m.Parameters.Skip(1))),
            _ => ("", null),
        };
        if (text is null) return false;
        // Betreiber lassen Angaben oft leer.
        if (text.Length == 0 && command == "admin") return true;
        Info(command.Length == 0 && m.Command == "263" ? Active : AskedIn(command), text);
        return true;
    }

    private Conversation AskedIn(string command) => _askedIn.TryGetValue(command, out var window) && Conversations.Contains(window) ? window : Status;

    /// <summary>Übersetzt die Fehler aus RFC 2812. Wo Server eigene Gründe nennen, steht ihr Text dabei.</summary>
    private static string DescribeError(IrcMessage m)
    {
        var text = m.Command switch
        {
            "401" => T("{0} gibt es hier nicht.", m[1]),
            "402" => T("Den Server {0} gibt es nicht.", m[1]),
            "403" => T("Den Channel {0} gibt es nicht.", m[1]),
            "404" => T("Die Nachricht an {0} kam nicht an{1}.", m[1], Server()),
            "405" => T("Du bist schon in zu vielen Channels, {0} geht nicht mehr.", m[1]),
            "406" => T("{0} war in letzter Zeit nicht hier.", m[1]),
            "407" => T("Zu viele Empfänger: {0}{1}.", m[1], Server()),
            "408" => T("Den Dienst {0} gibt es nicht.", m[1]),
            "409" or "411" => T("Es fehlt der Empfänger."),
            "412" => T("Es fehlt der Text."),
            "413" or "414" or "415" => T("Die Maske {0} ist nicht erlaubt{1}.", m[1], Server()),
            "421" => T("Den Befehl {0} kennt der Server nicht.", m[1]),
            "423" => T("Der Server nennt keinen Betreiber."),
            "424" => T("Der Server meldet einen Dateifehler{0}.", Server()),
            "431" => T("Es fehlt der Nick."),
            "432" => T("Der Nick {0} ist auf diesem Server nicht erlaubt{1}.", m[1], Server()),
            "433" => T("Der Nick {0} ist schon vergeben.", m[1]),
            "436" => T("Der Nick {0} ist doppelt im Netz.", m[1]),
            "437" => T("{0} ist gerade nicht verfügbar{1}.", m[1], Server()),
            "441" => T("{0} ist nicht in {1}.", m[1], m[2]),
            "442" => T("Du bist nicht in {0}.", m[1]),
            "443" => T("{0} ist schon in {1}.", m[1], m[2]),
            "444" => T("{0} ist nicht angemeldet.", m[1]),
            "445" => T("SUMMON ist auf diesem Server abgeschaltet."),
            "446" => T("USERS ist auf diesem Server abgeschaltet."),
            "451" => T("Du bist noch nicht angemeldet."),
            "461" => T("Für {0} fehlen Angaben.", m[1]),
            "462" => T("Du bist schon angemeldet."),
            "463" => T("Dein Rechner darf diesen Server nicht nutzen."),
            "464" => T("Das Passwort ist falsch."),
            "465" => T("Du bist auf diesem Server gesperrt{0}.", Server()),
            "466" => T("Der Server wird dich gleich sperren."),
            "467" => T("{0} hat schon einen Schlüssel.", m[1]),
            "471" => T("{0} ist voll.", m[1]),
            "472" => T("Den Modus {0} kennt der Server nicht.", m[1]),
            "473" => T("{0} ist nur für Eingeladene offen.", m[1]),
            "474" => T("Du bist in {0} gebannt.", m[1]),
            "475" => T("Für {0} brauchst du den richtigen Schlüssel: /join {1} Schlüssel", m[1], m[1]),
            "476" => T("{0} ist kein gültiger Channelname.", m[1]),
            // Manche Netze verlangen mit diesem Code eine Anmeldung bei NickServ.
            "477" => T("{0} lässt das nicht zu{1}.", m[1], Server()),
            "478" => T("Die Liste +{0} von {1} ist voll.", m[2], m[1]),
            "481" => T("Das dürfen nur Netzbetreiber."),
            "482" => T("Dafür musst du in {0} Operator sein.", m[1]),
            "483" => T("Einen Server kann man nicht trennen."),
            "484" => T("Deine Verbindung ist eingeschränkt{0}.", Server()),
            "485" => T("Das darf nur, wer den Channel gegründet hat{0}.", Server()),
            "491" => T("Von deinem Rechner aus kannst du kein Netzbetreiber werden."),
            "501" => T("Diesen Nutzermodus kennt der Server nicht."),
            "502" => T("Du kannst nur deine eigenen Modi ändern."),
            _ => null,
        };
        return text ?? string.Join(' ', m.Parameters.Skip(1));

        string Server() => m.Parameters.Count > 1 ? $" ({m.Last.TrimEnd('.')})" : "";
    }

    private string DescribeUser(IrcMessage m)
    {
        var flags = m[6];
        var name = m.Last.Split(' ', 2) is [_, var real] ? real : "";
        var details = new List<string> { $"{m[2]}@{m[3]}" };
        if (name.Length > 0) details.Add(name);
        details.Add(flags.StartsWith('G') ? T("abwesend") : T("anwesend"));
        if (flags.Contains('*')) details.Add(T("Netzbetreiber"));
        if (Features.IsChannel(m[1])) details.Add($"in {string.Concat(flags.Where(Features.PrefixSymbols.Contains))}{m[1]}");
        return $"{m[5]}: {string.Join(", ", details)}";
    }

    /// <summary>Jeder Eintrag sieht so aus: nick*=+user@host, mit * für Betreiber und - für Abwesende.</summary>
    private static string DescribeHosts(string entries)
    {
        var known = entries.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(e => HostEntry().Match(e)).Where(e => e.Success)
            .Select(e => T("{0} ist {1}, {2}{3}", e.Groups[1], e.Groups[4], (e.Groups[3].Value == "-" ? T("abwesend") : T("anwesend")), (e.Groups[2].Length > 0 ? T(", Netzbetreiber") : ""))).ToList();
        return known.Count > 0 ? string.Join("; ", known) : T("Keinen dieser Nicks gibt es gerade.");
    }

    /// <summary>Viele Server zählen hier unsichtbare Nutzer statt der Dienste aus dem RFC.</summary>
    private static string DescribeTotals(string text) => NetworkTotals().Match(text) is { Success: true } m
        ? T("Im Netz: {0} {1} {2} {3} auf {4} Servern", m.Groups[1], (m.Groups[3].Value == "invisible" ? T("sichtbare und") : T("Nutzer und")), m.Groups[2], (m.Groups[3].Value == "invisible" ? T("unsichtbare Nutzer") : T("Dienste")), m.Groups[4])
        : text;

    [GeneratedRegex(@"^There are (\d+) users and (\d+) (invisible|services) on (\d+) servers?\.?$")]
    private static partial Regex NetworkTotals();

    [GeneratedRegex(@"^I have (\d+) (?:clients|users)(?:, \d+ services)? and (\d+) servers?\.?$")]
    private static partial Regex LocalTotals();

    [GeneratedRegex(@"^Current (?:local|global) users:? (\d+),? +Max:? (\d+)\.?$", RegexOptions.IgnoreCase)]
    private static partial Regex CurrentTotals();

    [GeneratedRegex(@"^Server Up (\d+) days,? (\d+:\d+:\d+)$", RegexOptions.IgnoreCase)]
    private static partial Regex UpTime();

    [GeneratedRegex(@"^([^=*]+)(\*?)=([+-])(.+)$")]
    private static partial Regex HostEntry();

    // ---- Nick bei der Anmeldung ----

    private const int MaxNickAttempts = 6;
    private int _nickAttempts;

    /// <summary>Ohne gültigen Nick kommt keine Anmeldung zustande, deshalb probiert der Client andere.</summary>
    private async Task OnNickRefusedAsync(IrcMessage m)
    {
        var reason = m.Command == "431" ? T("Der Server hat keinen Nick bekommen.") : DescribeError(m);
        if (++_nickAttempts > MaxNickAttempts)
        {
            Status.AddError(T("{0} Wähle selbst einen anderen mit /nick name.", reason));
            return;
        }
        Nick = NextNick(Nick, isInvalid: m.Command is "431" or "432", _nickAttempts);
        Status.AddError(T("{0} Neuer Versuch als {1}.", reason, Nick));
        await SendAsync($"NICK {Nick}", true);
    }

    /// <summary>Der RFC garantiert nur neun Zeichen aus Buchstaben, Ziffern und wenigen Sonderzeichen.</summary>
    internal static string NextNick(string nick, bool isInvalid, int attempt)
    {
        const int SafeLength = 9;
        // Schneidet der Server lange Nicks ab, hilft Anhängen nicht. Nach zwei Versuchen deshalb kürzen und Ziffern dazu.
        if (!isInvalid && attempt <= 2) return nick + "_";
        var safe = string.Concat(nick.Where(c => char.IsAsciiLetterOrDigit(c) || "[]\\`_^{|}-".Contains(c))).TrimStart([.. "0123456789-"]);
        if (isInvalid && attempt == 1 && safe.Length > 0 && Cut(SafeLength) is var shorter && shorter != nick) return shorter;
        if (safe.Length == 0 || attempt > 4) safe = T("gast");
        return Cut(SafeLength - 4) + Random.Shared.Next(1000, 10000);

        string Cut(int length) => safe[..Math.Min(length, safe.Length)];
    }
}

namespace IrcClient.Core;

/// <summary>Ein Eingabefeld für einen Dienst-Befehl.</summary>
/// <param name="Key">Name des Platzhalters in den Befehlen.</param>
public sealed record ServiceField(string Key, string Label)
{
    public string Placeholder { get; init; } = "";
    /// <summary>Passwort: verdeckt eingegeben und aus den Antworten entfernt.</summary>
    public bool IsSecret { get; init; }
    /// <summary>Darf Leerzeichen enthalten, etwa ein Topic oder Grund.</summary>
    public bool IsText { get; init; }
    /// <summary>Wiederholung eines anderen Felds, muss mit ihm übereinstimmen.</summary>
    public string Repeats { get; init; } = "";
    /// <summary>Feste Auswahl aus Beschriftung und Wert, leer für freie Eingabe.</summary>
    public IReadOnlyList<(string Label, string Value)> Choices { get; init; } = [];
}

/// <summary>
/// Ein Knopf. In <paramref name="Command"/> steht <c>{feld}</c> für eine nötige und <c>{feld?}</c> für eine freiwillige Angabe.
/// </summary>
/// <param name="Confirm">Rückfrage vor dem Senden, für alles, was sich schlecht zurücknehmen lässt.</param>
public sealed record ServiceAction(string Label, string Command, string Confirm = "")
{
    /// <summary>Ändert das Kontopasswort auf den Wert dieses Felds.</summary>
    public string NewPassword { get; init; } = "";
    /// <summary>Selten gebraucht: erst nach "Mehr" zu sehen.</summary>
    public bool IsRare { get; init; }
}

public sealed record ServiceGroup(string Title, IReadOnlyList<ServiceField> Fields, IReadOnlyList<ServiceAction> Actions, string Hint = "")
{
    /// <summary>Der ganze Abschnitt wird selten gebraucht.</summary>
    public bool IsRare { get; init; }
}

/// <summary>Eine Seite für einen Dienst.</summary>
/// <param name="Service">Nick, unter dem der Dienst antwortet.</param>
/// <param name="Target">Ziel der Nachrichten.</param>
/// <param name="Shared">Felder über allen Gruppen, etwa der Channel.</param>
public sealed record ServicePage(string Title, string Service, string Target, IReadOnlyList<ServiceField> Shared, IReadOnlyList<ServiceGroup> Groups)
{
    public bool IsChannelPage => Shared.Any(f => f.Key == ServiceCatalog.Channel);
}

/// <summary>
/// Die Befehle der bekannten Dienste: NickServ und ChanServ nach der Hilfe von Atheme (Libera.Chat), Q nach der Hilfe von QuakeNet.
/// Ein weiterer Dienst ist nur eine weitere Seite.
/// </summary>
public static class ServiceCatalog
{
    public const string Channel = "channel";

    private static ServiceField Field(string key, string label, string placeholder = "") => new(key, label) { Placeholder = placeholder };
    private static ServiceField Secret(string key, string label) => new(key, label) { IsSecret = true };
    private static ServiceField Text(string key, string label, string placeholder = "") => new(key, label) { Placeholder = placeholder, IsText = true };
    private static ServiceGroup Group(string title, ServiceField[] fields, params ServiceAction[] actions) => new(title, fields, actions);
    private static ServiceAction Do(string label, string command) => new(label, command);
    private static ServiceAction Ask(string label, string command, string confirm) => new(label, command, confirm);
    private static ServiceAction Rare(ServiceAction action) => action with { IsRare = true };

    public static ServicePage NickServ() => new("NickServ", "NickServ", "NickServ", [],
    [
        Group(T("Anmelden"), [Field("account", T("Kontoname")), Secret("password", T("Passwort"))],
            Do(T("Anmelden"), "IDENTIFY {account?} {password}"),
            Do(T("Abmelden"), "LOGOUT"),
            Rare(Do(T("Status"), "STATUS")),
            Do(T("Kontoinfo"), "INFO {account?}"),
            Rare(Do(T("Meine Channels"), "LISTCHANS"))),
        new ServiceGroup(T("Nick"), [Field("nick", T("Nick")), Secret("nickPassword", T("Passwort, falls nicht angemeldet"))],
            [
                Do(T("Nick zurückholen"), "REGAIN {nick} {nickPassword?}"),
                Do(T("Alte Verbindung trennen"), "GHOST {nick} {nickPassword?}"),
                Rare(Do(T("Sperre aufheben"), "RELEASE {nick} {nickPassword?}")),
                Rare(Do(T("Aktuellen Nick zum Konto"), "GROUP")),
                Rare(Ask(T("Nick aus dem Konto lösen"), "UNGROUP {nick}", T("Danach kann jeder diesen Nick registrieren."))),
            ]),
        new ServiceGroup(T("Neues Konto"), [Secret("newAccountPassword", T("Passwort")), new("repeat", T("Passwort wiederholen")) { IsSecret = true, Repeats = "newAccountPassword" }, Field("email", T("E-Mail-Adresse"))],
            [Do(T("Aktuellen Nick registrieren"), "REGISTER {newAccountPassword} {email}")],
            T("Meist kommt danach eine E-Mail mit einem Code für das nächste Feld.")),
        Group(T("Bestätigen"), [Field("account", T("Kontoname")), Field("code", T("Code aus der E-Mail"))],
            Do(T("Registrierung bestätigen"), "VERIFY REGISTER {account} {code}"),
            Do(T("Neue E-Mail bestätigen"), "VERIFY EMAILCHG {account} {code}")),
        new ServiceGroup(T("Passwort ändern"), [Secret("new", T("Neues Passwort")), new("new2", T("Neues Passwort wiederholen")) { IsSecret = true, Repeats = "new" }],
            [new(T("Passwort ändern"), "SET PASSWORD {new}") { NewPassword = "new" }]) with { IsRare = true },
        Group(T("E-Mail"), [Field("newEmail", T("Neue E-Mail-Adresse")), Field("account", T("Kontoname"))],
            Do(T("E-Mail ändern"), "SET EMAIL {newEmail}"),
            Do(T("Passwort vergessen"), "SENDPASS {account}")) with { IsRare = true },
        Group(T("Schutz und Privatsphäre"), [],
            Do(T("Nick-Schutz an"), "SET ENFORCE ON"),
            Do(T("Nick-Schutz aus"), "SET ENFORCE OFF"),
            Do(T("E-Mail verbergen"), "SET HIDEMAIL ON"),
            Do(T("E-Mail zeigen"), "SET HIDEMAIL OFF"),
            Do(T("Angaben verbergen"), "SET PRIVATE ON"),
            Do(T("Angaben zeigen"), "SET PRIVATE OFF"),
            Do(T("Angemeldete Geräte"), "LISTLOGINS")) with { IsRare = true },
        new ServiceGroup(T("Anmeldung mit Zertifikat"), [Field("fingerprint", T("Fingerabdruck"))],
            [
                Do(T("Zertifikat dieser Verbindung eintragen"), "CERT ADD"),
                Do(T("Fingerabdruck eintragen"), "CERT ADD {fingerprint}"),
                Do(T("Eingetragene anzeigen"), "CERT LIST"),
                Ask(T("Fingerabdruck entfernen"), "CERT DEL {fingerprint}", T("Mit diesem Zertifikat meldet dich NickServ dann nicht mehr an.")),
            ]) with { IsRare = true },
        new ServiceGroup(T("Konto löschen"), [Field("account", T("Kontoname")), Field("key", T("Bestätigungscode von NickServ"))],
            [Ask(T("Konto löschen"), "DROP {account} {key?}", T("Konto {account} endgültig löschen. Alle Channel-Rechte gehen verloren."))],
            T("NickServ nennt beim ersten Mal einen Code. Erst mit ihm wird wirklich gelöscht.")) with { IsRare = true },
    ]);

    public static ServicePage ChanServ() => new("ChanServ", "ChanServ", "ChanServ", [Field(Channel, T("Channel"), "#channel")],
    [
        Group(T("Für dich"), [],
            Do(T("Op holen"), "OP {channel}"),
            Do(T("Op abgeben"), "DEOP {channel}"),
            Do(T("Voice holen"), "VOICE {channel}"),
            Do(T("Einladen lassen"), "INVITE {channel}"),
            Do(T("Mich entbannen"), "UNBAN {channel}"),
            Rare(Do(T("Meine Rechte"), "STATUS {channel}")),
            Rare(Do(T("Channelinfo"), "INFO {channel}"))),
        new ServiceGroup(T("Zugriffsrechte"),
            [
                Field("who", T("Nick, Konto oder Maske")),
                new("role", T("Rolle"))
                {
                    Choices =
                    [
                        (T("Voice beim Betreten"), "+Vv"), (T("Operator beim Betreten"), "+Oo"), (T("Darf sich Op holen"), "+o"),
                        (T("Verwalter: Op, Banns, Topic und Zugriffsliste"), "+AOefiorstv"),
                    ],
                },
                Field("flags", T("Eigene Flags"), "+Aiotv"),
            ],
            [
                Do(T("Liste anzeigen"), "FLAGS {channel}"),
                Do(T("Rolle geben"), "FLAGS {channel} {who} {role}"),
                Do(T("Flags setzen"), "FLAGS {channel} {who} {flags}"),
                Ask(T("Alle Rechte entziehen"), "FLAGS {channel} {who} -*", T("{who} verliert in {channel} alle Rechte.")),
                Rare(Do(T("Warum hat der Nick Rechte?"), "WHY {channel} {who}")),
            ]),
        new ServiceGroup(T("Banns und Ruhe"), [Field("mask", T("Nick oder Maske")), Text("reason", T("Grund"))],
            [
                Do(T("Kick"), "KICK {channel} {mask} {reason?}"),
                Do(T("Bannen"), "BAN {channel} {mask}"),
                Do(T("Entbannen"), "UNBAN {channel} {mask}"),
                Do(T("Stummschalten"), "QUIET {channel} {mask}"),
                Do(T("Wieder reden lassen"), "UNQUIET {channel} {mask}"),
                Rare(Do(T("Dauerbann"), "AKICK {channel} ADD {mask} !P {reason?}")),
                Rare(Do(T("Dauerbann aufheben"), "AKICK {channel} DEL {mask}")),
                Rare(Do(T("Dauerbanns anzeigen"), "AKICK {channel} LIST")),
            ]),
        new ServiceGroup(T("Einstellungen"), [Text("topic", T("Topic")), Field("modes", T("Feste Modi"), "+nt-k"), Text("greeting", T("Begrüßung beim Betreten"))],
            [
                Do(T("Topic setzen"), "TOPIC {channel} {topic}"),
                Do(T("Modi festhalten"), "SET {channel} MLOCK {modes}"),
                Do(T("Begrüßung setzen"), "SET {channel} ENTRYMSG {greeting}"),
                Do(T("ChanServ bleibt im Channel"), "SET {channel} GUARD ON"),
                Do(T("ChanServ bleibt draußen"), "SET {channel} GUARD OFF"),
                Do(T("Topic merken"), "SET {channel} KEEPTOPIC ON"),
                Do(T("Topic nicht merken"), "SET {channel} KEEPTOPIC OFF"),
                Do(T("Op nur laut Liste"), "SET {channel} SECURE ON"),
                Do(T("Op frei vergebbar"), "SET {channel} SECURE OFF"),
                Do(T("Rechte jetzt anwenden"), "SYNC {channel}"),
            ]) with { IsRare = true },
        Group(T("Channel registrieren"), [],
            Do(T("Registrieren"), "REGISTER {channel}")) with { IsRare = true },
        new ServiceGroup(T("Gefährlich"), [Field("founder", T("Neuer Gründer")), Field("key", T("Bestätigungscode von ChanServ"))],
            [
                Ask(T("Channel zurückerobern"), "RECOVER {channel}", T("Alle in {channel} verlieren Op, der Channel wird moderiert und nur für Eingeladene geöffnet.")),
                Ask(T("Gründer übertragen"), "SET {channel} FOUNDER {founder}", T("{founder} soll Gründer von {channel} werden.")),
                Ask(T("Registrierung löschen"), "DROP {channel} {key?}", T("Die Registrierung von {channel} mit allen Rechten endgültig löschen.")),
            ],
            T("Beim Löschen nennt ChanServ meist erst einen Code. Erst mit ihm wird wirklich gelöscht.")) with { IsRare = true },
    ]);

    /// <summary>Passwörter nimmt QuakeNet nur unter der vollen Adresse an, so kann sie auch kein Fremder abfangen.</summary>
    private const string QAddress = "Q@CServe.quakenet.org";

    public static ServicePage QAccount() => new(T("Konto"), "Q", QAddress, [],
    [
        Group(T("Anmelden"), [Field("account", T("Kontoname")), Secret("password", T("Passwort"))],
            Do(T("Anmelden"), "AUTH {account} {password}"),
            Do(T("Wer bin ich?"), "WHOAMI"),
            Rare(Do(T("Befehle anzeigen"), "SHOWCOMMANDS"))),
        new ServiceGroup(T("Neues Konto"), [Field("email", T("E-Mail-Adresse")), new("email2", T("E-Mail-Adresse wiederholen")) { Repeats = "email" }],
            [Do(T("Konto anlegen"), "HELLO {email} {email2}")],
            T("Q schickt Kontoname und Passwort per E-Mail.")),
        new ServiceGroup(T("Passwort ändern"), [Secret("old", T("Altes Passwort")), Secret("new", T("Neues Passwort")), new("new2", T("Neues Passwort wiederholen")) { IsSecret = true, Repeats = "new" }],
            [new(T("Passwort ändern"), "NEWPASS {old} {new} {new2}") { NewPassword = "new" }]) with { IsRare = true },
        Group(T("E-Mail"), [Secret("password", T("Passwort")), Field("newEmail", T("Neue E-Mail-Adresse")), new("newEmail2", T("E-Mail-Adresse wiederholen")) { Repeats = "newEmail" }],
            Do(T("E-Mail ändern"), "EMAIL {password} {newEmail} {newEmail2}")) with { IsRare = true },
        Group(T("Passwort vergessen"), [Field("email", T("E-Mail-Adresse"))],
            Do(T("Passwort anfordern"), "REQUESTPASSWORD {email}")) with { IsRare = true },
    ]);

    public static ServicePage QChannel() => new(T("Channel"), "Q", QAddress, [Field(Channel, T("Channel"), "#channel")],
    [
        Group(T("Für dich"), [],
            Do(T("Op holen"), "OP {channel}"),
            Do(T("Voice holen"), "VOICE {channel}"),
            Do(T("Einladen lassen"), "INVITE {channel}"),
            Do(T("Mich entbannen"), "UNBANME {channel}"),
            Do(T("Channelinfo"), "CHANSTAT {channel}")),
        new ServiceGroup(T("Zugriffsrechte"),
            [
                Field("who", T("Nick oder #Konto")),
                new("role", T("Rolle"))
                {
                    Choices =
                    [
                        (T("Voice beim Betreten"), "+gv"), (T("Operator beim Betreten"), "+ao"), (T("Darf sich Op holen"), "+o"),
                        (T("Verwalter: darf Rechte vergeben"), "+mo"), (T("Gebannt"), "+b"),
                    ],
                },
                Field("flags", T("Eigene Flags"), "+ao"),
            ],
            [
                Do(T("Liste anzeigen"), "CHANLEV {channel}"),
                Do(T("Rolle geben"), "CHANLEV {channel} {who} {role}"),
                Do(T("Flags setzen"), "CHANLEV {channel} {who} {flags}"),
                Ask(T("Alle Rechte entziehen"), "REMOVEUSER {channel} {who}", T("{who} verliert in {channel} alle Rechte.")),
            ]),
        new ServiceGroup(T("Banns"), [Field("mask", T("Maske"), "nick!*@*"), Field("duration", T("Dauer"), "1h30m"), Text("reason", T("Grund"))],
            [
                Do(T("Banns anzeigen"), "BANLIST {channel}"),
                Do(T("Dauerbann"), "PERMBAN {channel} {mask} {reason?}"),
                Do(T("Bann auf Zeit"), "TEMPBAN {channel} {mask} {duration} {reason?}"),
                Do(T("Bann aufheben"), "BANDEL {channel} {mask}"),
                Rare(Ask(T("Alle Banns entfernen"), "BANCLEAR {channel}", T("Alle Banns von Q in {channel} löschen."))),
                Rare(Ask(T("Alle entbannen"), "UNBANALL {channel}", T("Alle Banns im Channel {channel} aufheben."))),
            ]),
        new ServiceGroup(T("Einstellungen"),
            [Field("chanflags", T("Channel-Flags"), "+a-b"), Field("modes", T("Feste Modi"), "+nt"), Text("topic", T("Topic")), Text("greeting", T("Begrüßung beim Betreten")), Field("slots", T("Freie Plätze"), "5")],
            [
                Do(T("Flags anzeigen"), "CHANFLAGS {channel}"),
                Do(T("Flags setzen"), "CHANFLAGS {channel} {chanflags}"),
                Do(T("Modi anzeigen"), "CHANMODE {channel}"),
                Do(T("Modi festhalten"), "CHANMODE {channel} {modes}"),
                Do(T("Topic setzen"), "SETTOPIC {channel} {topic}"),
                Do(T("Begrüßung setzen"), "WELCOME {channel} {greeting}"),
                Do(T("Automatisches Limit setzen"), "AUTOLIMIT {channel} {slots}"),
            ]) with { IsRare = true },
        Group(T("Gefährlich"), [],
            Ask(T("Channel zurückerobern"), "RECOVER {channel}", T("In {channel} verlieren alle ungeschützten Operatoren Op, alle Banns und Sperren werden aufgehoben.")),
            Ask(T("Allen Op nehmen"), "DEOPALL {channel}", T("Alle ungeschützten Operatoren in {channel} verlieren Op.")),
            Ask(T("Sperren aufheben"), "CLEARCHAN {channel}", T("Die Modi i, k, l, m und r in {channel} entfernen."))) with { IsRare = true },
    ]);

    /// <summary>
    /// Setzt die Angaben in den Befehl ein.
    /// </summary>
    /// <exception cref="ArgumentException">Eine Angabe fehlt oder passt nicht, mit lesbarem Grund.</exception>
    public static string Build(string template, IReadOnlyList<ServiceField> fields, Func<string, string> value)
    {
        var words = new List<string>();
        foreach (var word in template.Split(' '))
        {
            if (!word.StartsWith('{'))
            {
                words.Add(word);
                continue;
            }
            var isOptional = word.EndsWith("?}", StringComparison.Ordinal);
            var field = fields.First(f => f.Key == word.Trim('{', '}', '?'));
            var text = Value(field);
            if (field.Repeats.Length == 0)
                foreach (var repeat in fields.Where(f => f.Repeats == field.Key))
                    if (Value(repeat) != text) throw new ArgumentException(T("„{0}“ und „{1}“ sind nicht gleich.", field.Label, repeat.Label));
            if (field.Repeats.Length > 0 && Value(fields.First(f => f.Key == field.Repeats)) != text)
                throw new ArgumentException(T("„{0}“ und „{1}“ sind nicht gleich.", fields.First(f => f.Key == field.Repeats).Label, field.Label));
            if (text.Length == 0)
            {
                if (!isOptional) throw new ArgumentException(T("Bitte ausfüllen: {0}", field.Label));
                continue;
            }
            if (text.Any(char.IsControl) && !field.IsText) throw new ArgumentException(T("„{0}“ darf keine Steuerzeichen enthalten.", field.Label));
            if (!field.IsText && text.Any(char.IsWhiteSpace)) throw new ArgumentException(T("„{0}“ darf keine Leerzeichen enthalten.", field.Label));
            words.Add(text);
        }
        return string.Join(' ', words);

        string Value(ServiceField field)
        {
            var text = value(field.Key);
            if (!field.IsSecret) text = text.Trim();
            if (field.Key == Channel && text.Length > 0 && !"#&+!".Contains(text[0])) text = "#" + text;
            return field.IsText ? text.ReplaceLineEndings(" ") : text;
        }
    }
}

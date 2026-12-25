using System.Text.RegularExpressions;

namespace IrcClient.Core;

/// <summary>
/// Was der Client nach dem Verbinden von selbst tut: eine Nachricht an einen Dienst wie NickServ oder Q schicken oder einen Befehl ausführen.
/// Platzhalter im Text: $me (eigener Nick), $konto, $passwort und [$konto] für ein Konto, das nur mitgeht, wenn eines eingetragen ist.
/// </summary>
public sealed partial record ConnectRule
{
    public const int MaxWaitSeconds = 60;

    public string Name { get; init; } = "";
    public bool Enabled { get; init; } = true;
    /// <summary>Nick des Dienstes, am besten mit Server (Q@CServe.quakenet.org). Leer, wenn <see cref="Text"/> ein Befehl ist.</summary>
    public string Target { get; init; } = "";
    public string Text { get; init; } = "";
    /// <summary>Erst ausführen, wenn der Client die Channels betreten hat.</summary>
    public bool AfterJoin { get; init; }
    /// <summary>Pause danach, z. B. damit der Dienst die Anmeldung vor dem Betreten der Channels bearbeitet.</summary>
    public int WaitSeconds { get; init; }

    public static ConnectRule NickServ { get; } = new() { Name = "NickServ", Target = "NickServ", Text = "IDENTIFY [$konto] $passwort" };

    /// <summary>Vorlagen für bekannte Dienste. Mit Serverangabe kann niemand anders den Nick tragen und das Passwort bekommen.</summary>
    public static IReadOnlyList<ConnectRule> Templates { get; } =
    [
        NickServ,
        new() { Name = "Q (QuakeNet)", Target = "Q@CServe.quakenet.org", Text = "AUTH $konto $passwort", WaitSeconds = 2 },
        new() { Name = "X (Undernet)", Target = "x@channels.undernet.org", Text = "LOGIN $konto $passwort", WaitSeconds = 2 },
        new() { Name = "AuthServ (GameSurge)", Target = "AuthServ@Services.GameSurge.net", Text = "AUTH $konto $passwort", WaitSeconds = 2 },
    ];

    [System.Text.Json.Serialization.JsonIgnore]
    public bool NeedsPassword => Placeholder().Matches(Text).Any(m => m.Value == "$passwort");

    /// <returns>Was an der Regel nicht geht, sonst null.</returns>
    public string? Check()
    {
        if (Text.Trim().Length == 0) return T("Es fehlt, was gesendet werden soll.");
        if ((Name + Target + Text).Any(char.IsControl)) return T("Zeilenumbrüche und Steuerzeichen gehen hier nicht.");
        if (WaitSeconds is < 0 or > MaxWaitSeconds) return T("Die Pause muss zwischen 0 und {0} Sekunden liegen.", MaxWaitSeconds);
        if (Target.Length == 0)
        {
            if (!Text.StartsWith('/')) return T("Trag einen Empfänger ein. Nur ein Befehl wie /mode geht ohne.");
            // Andere Befehle zeigen ihren Text im Fenster oder reichen ihn an Skripte weiter.
            return NeedsPassword && RawLine is null ? T("Ein Befehl mit $passwort geht nur als /raw, z. B. /raw AUTH $konto $passwort") : null;
        }
        if (Target.Any(c => char.IsWhiteSpace(c) || c == ',') || Target[0] == ':') return T("Der Empfänger ist ein einzelner Nick, z. B. Q@CServe.quakenet.org");
        if (NeedsPassword && (Target.Contains('#') || "&+!@%$".Contains(Target[0]))) return T("Das Passwort darf nicht an einen Channel gehen.");
        return null;
    }

    /// <summary>Die Zeile hinter /raw oder /quote, sonst null.</summary>
    internal string? RawLine => RawCommand().Match(Text) is { Success: true } match ? match.Groups[1].Value : null;

    /// <summary>Ersetzt alles in einem Durchgang, damit ein Passwort wie "a$me" unverändert bleibt.</summary>
    internal static string Expand(string text, string me, string account, string password) => Placeholder().Replace(text, m => m.Value switch
    {
        "$me" => me,
        "$konto" => account.Length > 0 ? account : me,
        "$passwort" => password,
        _ => account.Length > 0 ? account + (m.Value.EndsWith(' ') ? " " : "") : "",
    });

    [GeneratedRegex(@"\[\$konto\] ?|\$(?:me|konto|passwort)\b")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"^/!?(?:raw|quote) +(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex RawCommand();
}

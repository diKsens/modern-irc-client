using System.Text.RegularExpressions;

namespace IrcClient.Core;

public enum ScriptEvent { Text, Action, Notice, Join, Part, Kick, Nick, Quit, Connect }

public enum MenuKind { Nicklist, Channel, Query }

public sealed record ScriptError(int Line, string Message);

/// <param name="Title">Beschriftung oder "-" für eine Trennlinie.</param>
public sealed record ScriptMenuItem(MenuKind Menu, string Title, IReadOnlyList<string> Commands);

/// <summary>Werte für Platzhalter wie $nick, $chan und $1-.</summary>
public sealed record ScriptContext(string Me, string Network, string Channel, string Nick, string Arguments);

/// <summary>
/// Eine Teilmenge der mIRC-Skriptsprache: alias, on *:EREIGNIS:…: und menu.
/// Skripte können nur Befehle ausführen, die auch in der Eingabezeile möglich sind.
/// </summary>
public sealed partial class Script
{
    public static string Example => T("""
        ; Eigene Befehle, z. B. /hi anna
        alias hi { me begrüßt $1 }

        ; Aliase mit den Namen F1 bis F12 liegen auf den Funktionstasten
        alias F2 { away Bin gleich zurück }

        ; Reaktionen: TEXT, ACTION, NOTICE, JOIN, PART, KICK, NICK, QUIT und CONNECT
        ; on *:TEXT:*hallo*:#meinchannel:{ msg $chan Hallo $nick }

        ; Eigene Einträge im Rechtsklick-Menü: nicklist, channel oder query
        menu nicklist {
          Begrüßen:me begrüßt $1
        }
        """);

    public static Script Empty { get; } = new();

    private sealed record Handler(ScriptEvent Event, string Pattern, string Target, IReadOnlyList<string> Commands);

    private readonly Dictionary<string, IReadOnlyList<string>> _aliases = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Handler> _handlers = [];
    private readonly List<ScriptMenuItem> _menu = [];
    private readonly List<ScriptError> _errors = [];

    public IReadOnlyList<ScriptError> Errors => _errors;

    public IReadOnlyList<ScriptMenuItem> MenuItems => _menu;

    public IEnumerable<string> AliasNames => _aliases.Keys;

    public IReadOnlyList<string>? FindAlias(string name) => _aliases.GetValueOrDefault(name);

    /// <param name="target">Der Channel oder null bei privaten Nachrichten.</param>
    public IEnumerable<IReadOnlyList<string>> FindHandlers(ScriptEvent kind, string text, string? target, ServerFeatures features) => _handlers
        .Where(h => h.Event == kind && (h.Pattern.Length == 0 || Matches(h.Pattern, text)) && TargetMatches(h.Target, target, features))
        .Select(h => h.Commands);

    public static Script Parse(string source)
    {
        var script = new Script();
        var lines = source.ReplaceLineEndings("\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || line[0] == ';') continue;

            var start = i;
            var header = line;
            List<string> body;
            var brace = BlockStart(line);
            if (brace < 0) body = [];
            else
            {
                header = line[..brace].TrimEnd();
                body = [];
                var rest = line[(brace + 1)..].Trim();
                if (rest.EndsWith('}')) Append(rest[..^1]);
                else
                {
                    Append(rest);
                    while (++i < lines.Length && lines[i].Trim() != "}") Append(lines[i]);
                    if (i == lines.Length)
                    {
                        script._errors.Add(new(start + 1, T("Die schließende Klammer } fehlt.")));
                        break;
                    }
                }
            }

            if (script.AddBlock(header, brace >= 0, body) is { } error) script._errors.Add(new(start + 1, error));

            void Append(string text)
            {
                text = text.Trim();
                if (text.Length > 0 && text[0] != ';') body.Add(text);
            }
        }
        return script;
    }

    /// <summary>Eine Klammer öffnet nur am Wortanfang einen Block, damit Smileys wie :{ in Texten erlaubt bleiben.</summary>
    private static int BlockStart(string line)
    {
        var match = BlockPattern().Match(line);
        return match.Success ? match.Groups["brace"].Index : -1;
    }

    private string? AddBlock(string header, bool hasBlock, List<string> body)
    {
        var parts = header.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        switch (parts[0].ToLowerInvariant())
        {
            case "alias":
                if (parts.Length < 2) return T("So geht es: alias name { Befehle }");
                var name = parts[1].TrimStart('/');
                if (!hasBlock && parts.Length == 3) body = [parts[2]];
                if (body.Count == 0) return T("Der Alias {0} enthält keinen Befehl.", name);
                _aliases[name] = Commands(body);
                return CheckCommands(_aliases[name]);

            case "on":
                return AddHandler(header[2..].Trim(), hasBlock, body);

            case "menu":
                if (parts.Length < 2 || !Enum.TryParse<MenuKind>(parts[1], true, out var menu) || int.TryParse(parts[1], out _))
                    return T("Mögliche Menüs sind nicklist, channel und query.");
                foreach (var item in body)
                {
                    var colon = item.IndexOf(':');
                    if (item == "-") _menu.Add(new(menu, "-", []));
                    else if (colon <= 0 || colon == item.Length - 1) return T("Menüeinträge brauchen die Form Titel:Befehl, nicht \"{0}\".", item);
                    else
                    {
                        var commands = Commands([item[(colon + 1)..]]);
                        if (CheckCommands(commands) is { } error) return error;
                        _menu.Add(new(menu, item[..colon].Trim(), commands));
                    }
                }
                return null;

            default:
                return T("Unbekannter Anfang \"{0}\". Möglich sind alias, on und menu.", parts[0]);
        }
    }

    private string? AddHandler(string definition, bool hasBlock, List<string> body)
    {
        var fields = definition.Split(':', 3);
        if (fields.Length < 3 || fields[0].Trim() != "*") return T("So geht es: on *:TEXT:*muster*:#:{ Befehle }");
        if (!Enum.TryParse<ScriptEvent>(fields[1].Trim(), true, out var kind) || int.TryParse(fields[1], out _))
            return T("Das Ereignis {0} gibt es nicht. Möglich sind TEXT, ACTION, NOTICE, JOIN, PART, KICK, NICK, QUIT und CONNECT.", fields[1]);

        // Nach dem Ereignis folgen je nach Art Muster und Ziel, danach der Befehl.
        var count = kind switch { ScriptEvent.Text or ScriptEvent.Action or ScriptEvent.Notice => 2, ScriptEvent.Connect or ScriptEvent.Nick or ScriptEvent.Quit => 0, _ => 1 };
        var rest = fields[2].Split(':', count + 1);
        if (rest.Length < count || (!hasBlock && rest.Length <= count)) return T("Muster, Ziel oder Befehl fehlt.");
        if (!hasBlock) body = [rest[count]];

        var commands = Commands(body);
        if (commands.Count == 0) return T("Das Ereignis enthält keinen Befehl.");
        _handlers.Add(new(kind, count == 2 ? rest[0] : "", count == 0 ? "*" : rest[count - 1].Trim(), commands));
        return CheckCommands(commands);
    }

    private static List<string> Commands(IEnumerable<string> body) => body
        .SelectMany(line => line.Split(" | ")).Select(c => c.Trim().TrimStart('/')).Where(c => c.Length > 0).ToList();

    /// <summary>Der Befehl selbst muss feststehen, sonst könnten andere über den Nachrichtentext Befehle auslösen.</summary>
    private static string? CheckCommands(IReadOnlyList<string> commands)
    {
        var wrong = commands.FirstOrDefault(c => c[0] is '$' or '%' || c.Split(' ')[0].Contains('$'));
        if (wrong is not null) return T("Am Anfang muss ein fester Befehl stehen, nicht \"{0}\".", wrong);
        var control = commands.FirstOrDefault(c => c.Split(' ', '(')[0].ToLowerInvariant() is "if" or "else" or "elseif" or "while" or "var" or "set" or "return" or "halt" or "goto");
        return control is null ? null : T("\"{0}\" wird noch nicht unterstützt.", control.Split(' ', '(')[0]);
    }

    /// <summary>Ersetzt Platzhalter in einem Durchgang, eingesetzter Text wird also nie selbst ausgewertet.</summary>
    public static string Expand(string command, ScriptContext context)
    {
        var words = context.Arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return PlaceholderPattern().Replace(command, match =>
        {
            if (match.Groups["join"].Success) return "";
            if (match.Groups["hash"].Success) return context.Channel.Length > 0 ? context.Channel : "#";
            if (match.Groups["number"].Success)
            {
                var index = int.Parse(match.Groups["number"].Value) - 1;
                if (index < 0) return context.Arguments;
                if (index >= words.Length)
                    return match.Value.StartsWith("$$") ? throw new ArgumentException(T("Für diesen Befehl fehlt eine Angabe.")) : "";
                return match.Groups["rest"].Success ? string.Join(' ', words[index..]) : words[index];
            }
            if (match.Groups["low"].Success)
            {
                var (low, high) = (int.Parse(match.Groups["low"].Value), int.Parse(match.Groups["high"].Value));
                return Random.Shared.Next(Math.Min(low, high), Math.Max(low, high) + 1).ToString();
            }
            return match.Groups["name"].Value.ToLowerInvariant() switch
            {
                "nick" => context.Nick,
                "chan" => context.Channel,
                "me" => context.Me,
                "network" => context.Network,
                "time" => DateTime.Now.ToString("HH:mm:ss"),
                "date" => DateTime.Now.ToString("dd.MM.yyyy"),
                _ => match.Value,
            };
        });
    }

    private static bool Matches(string pattern, string text) =>
        System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(pattern.Replace("\\", "\\\\"), text);

    private static bool TargetMatches(string pattern, string? target, ServerFeatures features) => pattern switch
    {
        "*" => true,
        "#" => target is not null,
        "?" => target is null,
        _ => target is not null && pattern.Split(',').Any(p => features.Same(p.Trim(), target)),
    };

    [GeneratedRegex(@"^(alias\s+\S+\s+|menu\s+\S+\s*|on\s+.*:\s*)(?<brace>\{)(\s|$)", RegexOptions.IgnoreCase)]
    private static partial Regex BlockPattern();

    [GeneratedRegex(@"(?<join> \$\+ )|(?<!\S)(?<hash>#)(?!\S)|\$\$?(?<number>\d{1,3})(?<rest>-)?|\$rand\((?<low>\d{1,6}),\s*(?<high>\d{1,6})\)|\$(?<name>[a-z]+)", RegexOptions.IgnoreCase)]
    private static partial Regex PlaceholderPattern();
}

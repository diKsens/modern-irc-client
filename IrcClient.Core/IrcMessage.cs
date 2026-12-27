using System.Globalization;
using System.Text;

namespace IrcClient.Core;

/// <summary>Eine IRC-Nachricht nach RFC 2812, Abschnitt 2.3.1.</summary>
public sealed record IrcMessage(string? Prefix, string Command, IReadOnlyList<string> Parameters)
{
    public string? Nick => Prefix?.Split('!', 2)[0];

    /// <summary>Wann die Nachricht laut IRCv3 server-time gesendet wurde, sonst null.</summary>
    public DateTimeOffset? Time { get; init; }

    /// <summary>Die IRCv3 message-tags, Werte schon entschlüsselt. Leer, wenn die Zeile keine hat.</summary>
    public IReadOnlyDictionary<string, string> Tags { get; init; } = NoTags;

    private static readonly IReadOnlyDictionary<string, string> NoTags = new Dictionary<string, string>();

    /// <summary>Der Wert eines Tags, null wenn es fehlt.</summary>
    public string? Tag(string name) => Tags.TryGetValue(name, out var value) ? value : null;

    /// <summary>True, wenn die Nachricht von einem Nutzer stammt und nicht vom Server.</summary>
    public bool IsFromUser => Prefix?.Contains('!') == true;

    public string this[int index] => index < Parameters.Count ? Parameters[index] : "";

    public string Last => Parameters.Count > 0 ? Parameters[^1] : "";

    public static IrcMessage? Parse(string line)
    {
        var rest = line.AsSpan().TrimEnd("\r\n");
        string? prefix = null;
        IReadOnlyDictionary<string, string> tags = NoTags;

        // Tags kommen nur, wenn der Client sie angefordert hat.
        if (rest.StartsWith("@"))
        {
            var end = rest.IndexOf(' ');
            if (end < 0) return null;
            tags = ParseTags(rest[1..end]);
            rest = rest[(end + 1)..].TrimStart(' ');
        }

        if (rest.StartsWith(":"))
        {
            var end = rest.IndexOf(' ');
            if (end < 0) return null;
            prefix = rest[1..end].ToString();
            rest = rest[(end + 1)..].TrimStart(' ');
        }

        var parameters = new List<string>();
        string? command = null;

        while (!rest.IsEmpty)
        {
            if (command is not null && rest[0] == ':')
            {
                parameters.Add(rest[1..].ToString());
                break;
            }

            var end = rest.IndexOf(' ');
            var token = end < 0 ? rest : rest[..end];
            rest = end < 0 ? default : rest[(end + 1)..].TrimStart(' ');

            if (command is null) command = token.ToString().ToUpperInvariant();
            else parameters.Add(token.ToString());
        }

        return command is null ? null : new IrcMessage(prefix, command, parameters) { Tags = tags, Time = ParseTime(tags) };
    }

    private static DateTimeOffset? ParseTime(IReadOnlyDictionary<string, string> tags) =>
        tags.TryGetValue("time", out var value)
        && DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time)
        && time.Year is > 1970 and < 9000 ? time : null;

    private static Dictionary<string, string> ParseTags(ReadOnlySpan<char> text)
    {
        var tags = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var range in text.Split(';'))
        {
            var tag = text[range];
            if (tag.IsEmpty) continue;
            var equals = tag.IndexOf('=');
            // Kommt ein Tag doppelt, gilt das letzte.
            if (equals < 0) tags[tag.ToString()] = "";
            else tags[tag[..equals].ToString()] = Unescape(tag[(equals + 1)..]);
        }
        return tags;
    }

    private static string Unescape(ReadOnlySpan<char> value)
    {
        if (value.IndexOf('\\') < 0) return value.ToString();
        var result = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] != '\\') result.Append(value[i]);
            else if (++i < value.Length)
                result.Append(value[i] switch { ':' => ';', 's' => ' ', 'r' => '\r', 'n' => '\n', var other => other });
        }
        return result.ToString();
    }

    /// <summary>Ein Tag-Wert in der Schreibweise der Leitung.</summary>
    public static string EscapeTag(string value) =>
        value.Replace("\\", "\\\\").Replace(";", "\\:").Replace(" ", "\\s").Replace("\r", "\\r").Replace("\n", "\\n");
}

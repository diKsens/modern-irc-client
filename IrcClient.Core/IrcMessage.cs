using System.Globalization;

namespace IrcClient.Core;

/// <summary>Eine IRC-Nachricht nach RFC 2812, Abschnitt 2.3.1.</summary>
public sealed record IrcMessage(string? Prefix, string Command, IReadOnlyList<string> Parameters)
{
    public string? Nick => Prefix?.Split('!', 2)[0];

    /// <summary>Wann die Nachricht laut IRCv3 server-time gesendet wurde, sonst null.</summary>
    public DateTimeOffset? Time { get; init; }

    /// <summary>True, wenn die Nachricht von einem Nutzer stammt und nicht vom Server.</summary>
    public bool IsFromUser => Prefix?.Contains('!') == true;

    public string this[int index] => index < Parameters.Count ? Parameters[index] : "";

    public string Last => Parameters.Count > 0 ? Parameters[^1] : "";

    public static IrcMessage? Parse(string line)
    {
        var rest = line.AsSpan().TrimEnd("\r\n");
        string? prefix = null;
        DateTimeOffset? time = null;

        // Tags kommen nur, wenn der Client server-time angefordert hat.
        if (rest.StartsWith("@"))
        {
            var end = rest.IndexOf(' ');
            if (end < 0) return null;
            time = ParseTime(rest[1..end]);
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

        return command is null ? null : new IrcMessage(prefix, command, parameters) { Time = time };
    }

    private static DateTimeOffset? ParseTime(ReadOnlySpan<char> tags)
    {
        foreach (var range in tags.Split(';'))
        {
            var tag = tags[range];
            if (tag.StartsWith("time=")
                && DateTimeOffset.TryParse(tag[5..], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time)
                && time.Year is > 1970 and < 9000) return time;
        }
        return null;
    }
}

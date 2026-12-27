namespace IrcClient.Core;

/// <summary>Eigenschaften des Servers aus Numeric 005 (ISUPPORT), vorbelegt mit den Werten aus RFC 2812.</summary>
public sealed class ServerFeatures
{
    public string? Network { get; private set; }
    public string ChannelTypes { get; private set; } = "#&+!";

    /// <summary>Nutzermodi in absteigendem Rang, z. B. "ov", passend zu <see cref="PrefixSymbols"/> "@+".</summary>
    public string PrefixModes { get; private set; } = "ov";
    public string PrefixSymbols { get; private set; } = "@+";

    /// <summary>Höchste Länge eines Topics, 0 wenn der Server keine nennt.</summary>
    public int TopicLength { get; private set; }

    /// <summary>Höchstzahl der Einträge für MONITOR, null wenn der Server es nicht kann, 0 ohne Grenze.</summary>
    public int? MonitorLimit { get; private set; }
    /// <summary>Ob WHO mit Feldauswahl (WHOX) geht.</summary>
    public bool HasWhoX { get; private set; }

    /// <summary>Höchstzahl je CHATHISTORY, 0 wenn der Server keine nennt.</summary>
    public int HistoryLimit { get; private set; }
    /// <summary>Ob CHATHISTORY auch eine msgid als Stelle annimmt.</summary>
    public bool HistoryByMessageId { get; private set; } = true;

    private string[] _deniedTags = [];

    /// <summary>Ob der Server ein Client-Tag weiterreicht (ISUPPORT CLIENTTAGDENY).</summary>
    public bool AllowsClientTag(string name) => !_deniedTags.Contains(name) && (!_deniedTags.Contains("*") || _deniedTags.Contains("-" + name));

    private string[] _channelModes = ["beI", "kO", "l", "imnpstaqr"];
    private string _caseMapping = "rfc1459";

    public void Apply(IEnumerable<string> tokens)
    {
        foreach (var token in tokens)
        {
            var parts = token.Split('=', 2);
            var value = parts.Length > 1 ? parts[1] : "";
            switch (parts[0])
            {
                case "MONITOR": MonitorLimit = int.TryParse(value, out var limit) && limit > 0 ? limit : 0; break;
                case "CLIENTTAGDENY": _deniedTags = value.Split(',', StringSplitOptions.RemoveEmptyEntries); break;
                case "CHATHISTORY" when int.TryParse(value, out var most) && most >= 0: HistoryLimit = most; break;
                case "MSGREFTYPES" when value.Length > 0: HistoryByMessageId = value.Split(',').Contains("msgid"); break;
                case "WHOX": HasWhoX = true; break;
                case "NETWORK" when value.Length > 0: Network = value; break;
                case "TOPICLEN" when int.TryParse(value, out var length) && length > 0: TopicLength = length; break;
                case "CHANTYPES" when value.Length > 0: ChannelTypes = value; break;
                case "CASEMAPPING" when value.Length > 0: _caseMapping = value; break;
                case "CHANMODES" when value.Split(',') is { Length: >= 4 } modes: _channelModes = modes; break;
                case "PREFIX" when value.StartsWith('(') && value.IndexOf(')') is var end && end * 2 == value.Length:
                    PrefixModes = value[1..end];
                    PrefixSymbols = value[(end + 1)..];
                    break;
            }
        }
    }

    public bool IsChannel(string name) => name.Length > 0 && ChannelTypes.Contains(name[0]);

    /// <summary>Ob es den Channel-Modus auf diesem Server gibt.</summary>
    public bool HasChannelMode(char mode) => _channelModes.Any(m => m.Contains(mode));

    public bool ModeTakesParameter(char mode, bool adding) =>
        PrefixModes.Contains(mode) || _channelModes[0].Contains(mode) || _channelModes[1].Contains(mode) ||
        (adding && _channelModes[2].Contains(mode));

    public bool Same(string a, string b) => a.Length == b.Length && Compare(a, b) == 0;

    /// <summary>Wie <c>CompareOrdinal(Fold(a), Fold(b))</c>, aber ohne Kopien. In großen Channels läuft das millionenfach.</summary>
    public int Compare(string a, string b)
    {
        var length = Math.Min(a.Length, b.Length);
        for (var i = 0; i < length; i++)
            if (a[i] != b[i] && Lower(a[i], _caseMapping) - Lower(b[i], _caseMapping) is var difference and not 0) return difference;
        return a.Length - b.Length;
    }

    public string Fold(string name) => string.Create(name.Length, (name, _caseMapping), static (target, state) =>
    {
        for (var i = 0; i < target.Length; i++) target[i] = Lower(state.name[i], state._caseMapping);
    });

    private static char Lower(char c, string caseMapping) => c switch
    {
        >= 'A' and <= 'Z' => (char)(c + 32),
        '[' when caseMapping != "ascii" => '{',
        ']' when caseMapping != "ascii" => '}',
        '\\' when caseMapping != "ascii" => '|',
        '~' when caseMapping == "rfc1459" => '^',
        _ => c,
    };
}

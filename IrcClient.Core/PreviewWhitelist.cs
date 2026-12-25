using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

namespace IrcClient.Core;

/// <summary>
/// Seiten, deren Vorschau ohne Nachfrage lädt. Ein Eintrag gilt auch für alle Unterdomains, der genaueste gewinnt.
/// Die Liste kommt oft von anderen, deshalb werden unbrauchbare Einträge übergangen und gemeldet statt geraten.
/// </summary>
public sealed class PreviewWhitelist
{
    public const string FileName = "vorschau-whitelist.yaml";
    private const string Root = "whitelist";
    private const int MaxLength = 1024 * 1024, MaxEntries = 5000, MaxDepth = 8;

    // Große Dienste, bei denen der Absender des Links nicht mitlesen kann, wer ihn sieht.
    private static readonly string[] DefaultHosts =
    [
        "youtube.com", "youtu.be", "ytimg.com", "imgur.com", "giphy.com", "tenor.com", "redd.it", "reddit.com", "redditmedia.com",
        "github.com", "githubusercontent.com", "githubassets.com", "wikipedia.org", "wikimedia.org", "vimeo.com", "vimeocdn.com",
        "twitch.tv", "jtvnw.net", "steamstatic.com", "steampowered.com", "flickr.com", "staticflickr.com",
    ];

    private static string Header => T("""
        # Whitelist für die Vorschau
        #
        # Bei diesen Seiten lädt der Client Bilder, Videos und Webseiten von selbst.
        # Bei allen anderen fragt er vorher, weil der Server dabei deine IP-Adresse sieht.
        #
        #   - example.org                      alles, auch von Unterdomains wie bilder.example.org
        #   - example.org: [bilder, videos]    nur diese Arten, möglich sind bilder, videos und webseiten
        #   - werbung.example.org: []          nie von selbst, auch wenn example.org eingetragen ist
        #
        # Die Datei lässt sich weitergeben und in den Einstellungen des Clients importieren.

        """);

    public static PreviewWhitelist Empty { get; } = new(new Dictionary<string, PreviewChoice>());
    public static PreviewWhitelist Default { get; } = new(DefaultHosts.ToDictionary(h => h, _ => PreviewChoice.All));

    public PreviewWhitelist(IReadOnlyDictionary<string, PreviewChoice> entries) => Entries = entries;

    /// <summary>Hostnamen in Kleinbuchstaben und ASCII, mit den Arten, die von selbst laden.</summary>
    public IReadOnlyDictionary<string, PreviewChoice> Entries { get; }

    /// <summary>Ob eine Verbindung zu dieser Adresse ohne Nachfrage erlaubt ist. Nur HTTPS, sonst könnte jeder unterwegs mitlesen.</summary>
    public bool Lists(Uri address) => Find(address) != default;

    /// <summary>Ob die Vorschau zu diesem Link ohne Nachfrage laden darf, soweit sich das am Link erkennen lässt.</summary>
    public bool MayLoad(Uri link) => Find(link).MayLoad(link);

    /// <summary>Welche Arten von dieser Adresse ohne Nachfrage laden.</summary>
    public PreviewChoice Find(Uri address)
    {
        if (address.Scheme != Uri.UriSchemeHttps || !address.IsDefaultPort) return default;
        for (var host = address.IdnHost.ToLowerInvariant(); ; host = host[(host.IndexOf('.') + 1)..])
        {
            if (Entries.TryGetValue(host, out var choice)) return choice;
            if (!host.Contains('.')) return default;
        }
    }

    /// <summary>Macht aus einer Eingabe wie "https://www.example.org/bild" oder "*.example.org" den Hostnamen für die Liste.</summary>
    public static bool TryParseHost(string input, [NotNullWhen(true)] out string? host)
    {
        host = null;
        var text = input.Trim();
        if (text.Contains("://"))
        {
            if (!Uri.TryCreate(text, UriKind.Absolute, out var link)) return false;
            text = link.IdnHost;
            if (text.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) text = text[4..];
        }
        if (text.StartsWith("*.")) text = text[2..];
        try { text = new IdnMapping().GetAscii(text).ToLowerInvariant(); }
        catch (ArgumentException) { return false; }
        // Eine bloße Endung wie "de" würde fast alles erlauben, und eine IP-Adresse gehört niemandem dauerhaft.
        if (!text.Contains('.') || text.EndsWith('.') || Uri.CheckHostName(text) != UriHostNameType.Dns || text[(text.LastIndexOf('.') + 1)..].All(char.IsAsciiDigit)) return false;
        host = text;
        return true;
    }

    /// <summary>Nimmt Einträge dazu und entfernt keine. Bei gleichem Namen gelten die Arten von beiden.</summary>
    public PreviewWhitelist Merge(PreviewWhitelist other)
    {
        var entries = new Dictionary<string, PreviewChoice>(Entries);
        foreach (var (host, choice) in other.Entries) entries[host] = entries.GetValueOrDefault(host) | choice;
        return new(entries);
    }

    // ---- YAML ----

    /// <param name="errors">Einträge, die übergangen wurden.</param>
    /// <exception cref="InvalidDataException">Das ist keine lesbare Whitelist.</exception>
    public static PreviewWhitelist Parse(string yaml, out IReadOnlyList<string> errors)
    {
        var problems = new List<string>();
        errors = problems;
        var entries = new Dictionary<string, PreviewChoice>();
        foreach (var item in Items(yaml, out _))
        {
            if (Read(item, out var error) is not { } entry) problems.Add(T("Zeile {0}: {1}", item.Start.Line, error));
            else entries[entry.Host] = entries.GetValueOrDefault(entry.Host) | entry.Choice;
        }
        if (entries.Count > MaxEntries) throw new InvalidDataException(T("Die Liste hat mehr als {0} Einträge.", MaxEntries));
        return new(entries);
    }

    public string ToYaml()
    {
        var text = new StringBuilder(Header).Append(Root).Append(Entries.Count == 0 ? ": []\n" : ":\n");
        foreach (var (host, choice) in Entries.OrderBy(e => e.Key, StringComparer.Ordinal)) text.Append("  - ").Append(Format(host, choice)).Append('\n');
        return text.ToString();
    }

    /// <summary>
    /// Überträgt die Liste in einen vorhandenen Text und ändert dabei nur die Zeilen, die sich unterscheiden.
    /// So bleiben Kommentare und Reihenfolge von Hand gepflegter Dateien erhalten.
    /// </summary>
    public string UpdateYaml(string yaml)
    {
        try
        {
            var updated = Edit(yaml);
            // Ungewöhnlich geschriebene Dateien trifft die Änderung vielleicht falsch, dann lieber sauber neu schreiben.
            if (SameAs(Parse(updated, out _))) return updated;
        }
        catch (InvalidDataException) { }
        return ToYaml();
    }

    public bool SameAs(PreviewWhitelist other) => Entries.Count == other.Entries.Count && Entries.All(e => other.Entries.TryGetValue(e.Key, out var choice) && choice == e.Value);

    private string Edit(string yaml)
    {
        var items = Items(yaml, out var rootLine);
        var newLine = yaml.Contains("\r\n") ? "\r\n" : "\n";
        var lines = yaml.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        var missing = new Dictionary<string, PreviewChoice>(Entries);
        var removed = new List<(int From, int To)>();
        var (insertAt, indent) = (rootLine, "  ");
        foreach (var item in items)
        {
            var (from, to) = ((int)item.Start.Line - 1, LastLine(item));
            if (!lines[from].TrimStart().StartsWith('-')) throw new InvalidDataException(T("Die Einträge stehen nicht untereinander."));
            (insertAt, indent) = (to + 1, lines[from][..lines[from].IndexOf('-')]);
            if (Read(item, out _) is not { } entry) continue; // Vielleicht aus einer neueren Version, stehen lassen.
            if (!missing.Remove(entry.Host, out var wanted)) removed.Add((from, to));
            else if (wanted != entry.Choice)
            {
                var comment = from == to && lines[from].IndexOf(" #", StringComparison.Ordinal) is > 0 and var start ? "  " + lines[from][start..].TrimStart() : "";
                lines[from] = $"{indent}- {Format(entry.Host, wanted)}{comment}";
                if (to > from) removed.Add((from + 1, to));
            }
        }
        lines.InsertRange(insertAt, missing.OrderBy(e => e.Key, StringComparer.Ordinal).Select(e => $"{indent}- {Format(e.Key, e.Value)}"));
        foreach (var (from, to) in Enumerable.Reverse(removed)) lines.RemoveRange(from, to - from + 1);
        return string.Join(newLine, lines);
    }

    private static int LastLine(YamlNode item)
    {
        var last = item is YamlMappingNode { Children.Count: > 0 } map ? map.Children[^1].Value : item;
        if (last is YamlSequenceNode { Style: SequenceStyle.Block, Children.Count: > 0 } list) last = list.Children[^1];
        return (int)last.End.Line - 1;
    }

    private static string Format(string host, PreviewChoice choice)
    {
        if (choice == PreviewChoice.All) return host;
        var kinds = new[] { (choice.Images, "bilder"), (choice.Videos, "videos"), (choice.Pages, "webseiten") }.Where(k => k.Item1).Select(k => k.Item2);
        return $"{host}: [{string.Join(", ", kinds)}]";
    }

    /// <summary>Liefert die einzelnen Einträge.</summary>
    /// <param name="end">Zeile, ab der in einer leeren Liste der erste Eintrag stehen kann.</param>
    private static IList<YamlNode> Items(string yaml, out int end)
    {
        if (yaml.Length > MaxLength) throw new InvalidDataException(T("Die Datei ist zu groß."));
        try
        {
            // Der eigentliche Leser ruft sich je Ebene selbst auf. Eine Datei aus lauter Klammern würde den Client sonst abstürzen lassen.
            var parser = new Parser(new StringReader(yaml));
            for (var depth = 0; parser.MoveNext();)
            {
                if ((depth += parser.Current!.NestingIncrease) > MaxDepth) throw new InvalidDataException(T("Die Datei ist zu tief verschachtelt."));
                if (parser.Current is AnchorAlias) throw new InvalidDataException(T("Verweise (*name) sind in der Whitelist nicht möglich."));
            }

            var stream = new YamlStream();
            stream.Load(new StringReader(yaml));
            var root = stream.Documents.Count > 0 ? stream.Documents[0].RootNode : new YamlScalarNode("");
            end = 0;
            var list = root;
            if (root is YamlMappingNode map)
            {
                var (key, value) = map.Children.FirstOrDefault(c => c.Key is YamlScalarNode { Value: { } name } && name.Equals(Root, StringComparison.OrdinalIgnoreCase));
                if (key is null) throw new InvalidDataException(T("In der Datei fehlt der Eintrag \"{0}:\".", Root));
                (list, end) = (value, (int)key.End.Line);
            }
            return list switch
            {
                YamlSequenceNode sequence => sequence.Children,
                YamlScalarNode { Value: null or "" or "~" or "null" } when root is YamlMappingNode => [],
                _ => throw new InvalidDataException(T("Das ist keine Liste von Seiten.")),
            };
        }
        catch (Exception ex) when (ex is YamlException or ArgumentException or InvalidOperationException)
        {
            throw new InvalidDataException(ex is YamlException { Start.Line: > 0 } yamlError ? T("Zeile {0} ist kein gültiges YAML.", yamlError.Start.Line) : T("Die Datei ist kein gültiges YAML."), ex);
        }
    }

    private static (string Host, PreviewChoice Choice)? Read(YamlNode item, out string error)
    {
        var (name, kinds) = item switch
        {
            YamlScalarNode scalar => (scalar.Value, null),
            YamlMappingNode { Children.Count: 1 } map when map.Children[0].Key is YamlScalarNode key => (key.Value, map.Children[0].Value),
            _ => (null, (YamlNode?)null),
        };
        error = T("\"{0}\" ist keine Domain.", Shorten(name ?? item.ToString()));
        if (name is null || !TryParseHost(name, out var host)) return null;
        if (kinds is null) return (host, PreviewChoice.All);

        var choice = default(PreviewChoice);
        foreach (var kind in kinds is YamlSequenceNode list ? list.Children : [kinds])
        {
            var text = (kind as YamlScalarNode)?.Value ?? "";
            PreviewChoice? known = text.ToLowerInvariant() switch
            {
                "bilder" or "bild" or "images" or "image" => new(true, false, false),
                "videos" or "video" => new(false, true, false),
                "webseiten" or "webseite" or "websites" or "website" or "pages" or "page" or "urls" or "url" => new(false, false, true),
                "alles" or "all" => PreviewChoice.All,
                _ => null,
            };
            if (known is null)
            {
                error = T("\"{0}\" bei {1} ist unbekannt. Möglich sind bilder, videos und webseiten.", Shorten(text), host);
                return null;
            }
            choice |= known.Value;
        }
        return (host, choice);
    }

    private static string Shorten(string text) => text.Length <= 60 ? text : text[..60] + "…";
}

/// <summary>Die Whitelist auf der Platte. Änderungen aus einem Editor gelten ohne Neustart.</summary>
public sealed class WhitelistFile(string path)
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(1);
    private PreviewWhitelist _list = PreviewWhitelist.Empty;
    private (DateTime Time, long Length)? _loaded;
    private long _checked;

    public string Path => path;

    /// <summary>Warum die Datei nicht zu lesen ist, sonst leer. Solange lädt nichts von selbst.</summary>
    public string Error { get; private set; } = "";

    /// <summary>Einzelne Einträge, die übergangen wurden.</summary>
    public IReadOnlyList<string> Problems { get; private set; } = [];

    public PreviewWhitelist Current
    {
        get
        {
            if (_checked == 0 || Stopwatch.GetElapsedTime(_checked) > CheckInterval) Reload();
            return _list;
        }
    }

    /// <summary>Liest die Datei neu, wenn sie sich geändert hat. Fehlt sie, entsteht sie mit den vorgegebenen Seiten.</summary>
    public void Reload()
    {
        _checked = Stopwatch.GetTimestamp();
        try
        {
            if (!File.Exists(path)) Write(PreviewWhitelist.Default.ToYaml());
            var info = new FileInfo(path);
            var state = (info.LastWriteTimeUtc, info.Length);
            if (state == _loaded) return;
            var list = PreviewWhitelist.Parse(ReadText(path), out var problems);
            // Dieselbe Liste behalten, wenn sich nur Kommentare geändert haben, damit fertige Vorschauen gültig bleiben.
            if (!list.SameAs(_list)) _list = list;
            (_loaded, Problems, Error) = (state, problems, "");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            (_list, _loaded, Problems, Error) = (PreviewWhitelist.Empty, null, [], ex.Message);
        }
    }

    /// <summary>Speichert, was sich zwischen den beiden Listen geändert hat. Was inzwischen in der Datei dazukam, bleibt erhalten.</summary>
    /// <exception cref="IOException">Schreiben geht nicht.</exception>
    public void Save(PreviewWhitelist before, PreviewWhitelist after)
    {
        Reload();
        var entries = new Dictionary<string, PreviewChoice>(_list.Entries);
        foreach (var host in before.Entries.Keys.Except(after.Entries.Keys)) entries.Remove(host);
        foreach (var (host, choice) in after.Entries)
            if (!before.Entries.TryGetValue(host, out var old) || old != choice) entries[host] = choice;
        var list = new PreviewWhitelist(entries);
        try
        {
            // Eine beschädigte Datei aufheben, vielleicht steckt Handarbeit darin.
            if (Error.Length > 0 && File.Exists(path)) File.Copy(path, path + ".defekt", overwrite: true);
            Write(Error.Length > 0 ? list.ToYaml() : list.UpdateYaml(ReadText(path)));
        }
        catch (UnauthorizedAccessException ex) { throw new IOException(ex.Message, ex); }
        Reload();
    }

    /// <summary>Liest eine Whitelist von anderen.</summary>
    /// <exception cref="IOException">Die Datei ist nicht lesbar oder keine Whitelist.</exception>
    public static PreviewWhitelist Import(string source, out IReadOnlyList<string> problems)
    {
        try { return PreviewWhitelist.Parse(ReadText(source), out problems); }
        catch (Exception ex) when (ex is InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { throw new IOException(ex.Message, ex); }
    }

    private static string ReadText(string source)
    {
        if (new FileInfo(source).Length > 4 * 1024 * 1024) throw new InvalidDataException(T("Die Datei ist zu groß."));
        return File.ReadAllText(source);
    }

    private void Write(string text)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        // Erst daneben schreiben, damit ein Absturz die alte Liste nicht zerstört.
        File.WriteAllText(path + ".neu", text);
        File.Move(path + ".neu", path, overwrite: true);
    }
}

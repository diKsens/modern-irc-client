using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using System.Xml.XPath;

namespace IrcClient.Core;

/// <summary>Womit eine <see cref="UploadTemplate"/> gefüllt wird. Die Antwort fehlt, solange noch nichts hochgeladen ist.</summary>
internal sealed record UploadValues(string FileName, string Response = "", string ResponseUrl = "", HttpHeaders[]? Headers = null, string Input = "", string Syntax = "");

/// <summary>
/// Text mit Platzhaltern aus einer ShareX-Datei, etwa <c>https://i.example/{json:files[0].name}</c>.
/// Ein Gegenschrägstrich vor geschweifter Klammer, senkrechtem Strich oder Gegenschrägstrich hebt deren Bedeutung auf.
/// </summary>
internal sealed class UploadTemplate
{
    private const int MaxDepth = 8;

    private readonly List<object> _parts; // Text oder Function

    private sealed record Function(string Name, List<UploadTemplate> Arguments);

    private UploadTemplate(List<object> parts) => _parts = parts;

    /// <summary>Ob die Antwort des Servers gebraucht wird.</summary>
    public bool UsesResponse => Uses("response", "responseurl", "header", "json", "xml", "regex");

    /// <summary>Ob der hochzuladende Text eingesetzt wird.</summary>
    public bool UsesInput => Uses("input");

    /// <summary>Ob eine Weiterleitung zum Ergebnis gehört und kein Fehler ist.</summary>
    public bool UsesRedirect => Uses("responseurl", "header");

    private bool Uses(params string[] names) =>
        _parts.OfType<Function>().Any(f => names.Contains(f.Name) || f.Arguments.Any(a => a.Uses(names)));

    /// <exception cref="FormatException">Der Text ist fehlerhaft oder nutzt etwas, das dieser Client nicht kann.</exception>
    public static UploadTemplate Parse(string text)
    {
        var position = 0;
        return Parse(text, ref position, 0);
    }

    private static UploadTemplate Parse(string text, ref int position, int depth)
    {
        if (depth > MaxDepth) throw new FormatException(T("Die Platzhalter sind zu tief verschachtelt."));
        var parts = new List<object>();
        var literal = new StringBuilder();
        for (; position < text.Length; position++)
        {
            var c = text[position];
            if (c == '\\' && position + 1 < text.Length && text[position + 1] is '{' or '}' or '|' or '\\') literal.Append(text[++position]);
            else if (depth > 0 && c is '|' or '}') break;
            // In JSON-Vorlagen stehen Klammern oft ohne Gegenschrägstrich.
            else if (c == '{' && text.AsSpan(position + 1).TrimStart() is not ['"' or '{' or '}', ..])
            {
                Flush();
                position++;
                parts.Add(ParseFunction(text, ref position, depth + 1));
            }
            else literal.Append(c);
        }
        Flush();
        return new(parts);

        void Flush()
        {
            if (literal.Length > 0) parts.Add(literal.ToString());
            literal.Clear();
        }
    }

    private static Function ParseFunction(string text, ref int position, int depth)
    {
        var start = position;
        while (position < text.Length && text[position] is not (':' or '}')) position++;
        if (position >= text.Length) throw new FormatException(T("Eine geschweifte Klammer ist nicht geschlossen."));
        var name = text[start..position].Trim().ToLowerInvariant();
        var arguments = new List<UploadTemplate>();
        while (text[position] != '}')
        {
            position++;
            arguments.Add(Parse(text, ref position, depth));
            if (position >= text.Length) throw new FormatException(T("Eine geschweifte Klammer ist nicht geschlossen."));
        }
        var (least, most) = name switch
        {
            "response" or "responseurl" or "filename" or "input" or "syntax" => (0, 0),
            "header" or "base64" => (1, 1),
            "json" or "xml" => (1, 2),
            "regex" => (1, 3),
            "random" => (1, 100),
            "select" or "inputbox" or "outputbox" or "prompt" => throw new FormatException(T("Der Platzhalter {{{0}}} fragt bei jedem Hochladen nach. Das kann dieser Client nicht.", name)),
            _ => throw new FormatException(T("Den Platzhalter {{{0}}} kennt dieser Client nicht.", name.Length > 30 ? name[..30] + "…" : name)),
        };
        if (arguments.Count < least || arguments.Count > most) throw new FormatException(T("Der Platzhalter {{{0}}} hat die falsche Zahl von Angaben.", name));
        return new(name, arguments);
    }

    /// <summary>Setzt die Werte ein.</summary>
    /// <param name="encode">Kodiert eingesetzte Werte, aber nicht den festen Text.</param>
    /// <exception cref="FormatException">Die Antwort enthält nicht, was erwartet wird.</exception>
    public string Fill(UploadValues values, Func<string, string>? encode = null)
    {
        var result = new StringBuilder();
        foreach (var part in _parts)
        {
            if (part is not Function function) result.Append((string)part);
            else if (Call(function, values) is var value) result.Append(encode is null ? value : encode(value));
        }
        return result.ToString();
    }

    private static string Call(Function function, UploadValues values)
    {
        var a = function.Arguments.Select(x => x.Fill(values)).ToList();
        return function.Name switch
        {
            "response" => values.Response.Trim(),
            "responseurl" => values.ResponseUrl,
            "filename" => values.FileName,
            "input" => values.Input,
            "syntax" => values.Syntax, // Nur in der eigenen Vorlage für dpaste, ShareX kennt das nicht.
            "header" => values.Headers?.Select(h => h.TryGetValues(a[0], out var found) ? string.Join(",", found) : null).FirstOrDefault(v => v is not null)
                ?? throw new FormatException(T("In der Antwort fehlt die Kopfzeile {0}.", a[0])),
            "base64" => Convert.ToBase64String(Encoding.UTF8.GetBytes(a[0])),
            "random" => a[Random.Shared.Next(a.Count)],
            "json" => Json(a.Count > 1 ? a[0] : values.Response, a[^1]),
            "xml" => Xml(a.Count > 1 ? a[0] : values.Response, a[^1]),
            _ => a.Count > 2 ? Match(a[0], a[1], a[2]) : Match(values.Response, a[0], a.Count > 1 ? a[1] : ""),
        };
    }

    private static string Json(string input, string path)
    {
        try
        {
            using var document = JsonDocument.Parse(input);
            var current = document.RootElement;
            foreach (var step in Steps(path))
            {
                if (current.ValueKind == JsonValueKind.Array && int.TryParse(step, out var index) && index >= 0 && index < current.GetArrayLength()) current = current[index];
                else if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(step, out current)) throw new FormatException(T("In der Antwort fehlt „{0}“.", path));
            }
            return current.ValueKind == JsonValueKind.Null ? "" : current.ToString();
        }
        catch (JsonException) { throw new FormatException(T("Die Antwort ist kein JSON.")); }
    }

    /// <summary>Zerlegt einen einfachen JSONPath wie <c>$.data['link'][0]</c>.</summary>
    private static IEnumerable<string> Steps(string path)
    {
        var rest = path.Trim();
        if (rest.StartsWith('$')) rest = rest[1..];
        var i = 0;
        while (i < rest.Length)
        {
            if (rest[i] == '.') i++;
            if (i < rest.Length && rest[i] == '[')
            {
                var end = rest.IndexOf(']', i);
                if (end < 0) throw new FormatException(T("Der Pfad „{0}“ ist unvollständig.", path));
                yield return rest[(i + 1)..end].Trim('\'', '"');
                i = end + 1;
                continue;
            }
            var next = rest.IndexOfAny(['.', '['], i);
            if (next < 0) next = rest.Length;
            if (next == i) throw new FormatException(T("Den Pfad „{0}“ versteht dieser Client nicht.", path));
            yield return rest[i..next];
            i = next;
        }
    }

    private static string Xml(string input, string path)
    {
        try
        {
            using var reader = XmlReader.Create(new StringReader(input), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            var found = XDocument.Load(reader).XPathEvaluate(path);
            var value = found is IEnumerable<object> nodes ? nodes.FirstOrDefault() : found;
            return value switch
            {
                XElement element => element.Value,
                XAttribute attribute => attribute.Value,
                XText text => text.Value,
                null => throw new FormatException(T("In der Antwort fehlt „{0}“.", path)),
                _ => value.ToString() ?? "",
            };
        }
        catch (XmlException) { throw new FormatException(T("Die Antwort ist kein XML.")); }
        catch (Exception ex) when (ex is XPathException or InvalidOperationException) { throw new FormatException(T("Den XML-Pfad „{0}“ versteht dieser Client nicht.", path)); }
    }

    private static string Match(string input, string pattern, string group)
    {
        try
        {
            var match = Regex.Match(input, pattern, RegexOptions.None, TimeSpan.FromSeconds(1));
            var found = group.Length == 0 ? match : match.Groups[group];
            return match.Success && found.Success ? found.Value : throw new FormatException(T("In der Antwort steht nicht, was die Datei erwartet."));
        }
        catch (Exception ex) when (ex is ArgumentException or RegexMatchTimeoutException) { throw new FormatException(T("Der Suchausdruck in der Datei funktioniert nicht.")); }
    }
}

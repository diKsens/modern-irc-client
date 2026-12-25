using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace IrcClient.Core;

/// <summary>Ein Server zum Hochladen von Bildern oder Texten, wie ihn eine ShareX-Datei (.sxcu) beschreibt.</summary>
public sealed partial class UploadServer
{
    public const string Extension = ".sxcu";
    private const int MaxLength = 256 * 1024;

    private UploadServer() { }

    public string Name { get; private init; } = "";
    /// <summary>Wohin die Bilder gehen, zum Anzeigen.</summary>
    public string Host { get; private init; } = "";
    /// <summary>Ohne HTTPS gehen Bild und Schlüssel lesbar durchs Netz.</summary>
    public bool IsEncrypted { get; private init; }

    public bool TakesImages { get; private init; }
    public bool TakesText { get; private init; }

    /// <summary>Wie die Anfrage aufgebaut ist: MultipartFormData, Binary, FormURLEncoded oder JSON.</summary>
    internal string Body { get; private init; } = "";
    /// <summary>Der Text steht in den Angaben ({input}), sonst geht er als Datei raus.</summary>
    internal bool SendsInput { get; private init; }
    internal UploadTemplate? Data { get; private init; }
    internal HttpMethod Method { get; init; } = null!;
    internal string FormName { get; init; } = null!;
    internal UploadTemplate Address { get; init; } = null!;
    internal IReadOnlyList<(string Name, UploadTemplate Value)> Parameters { get; init; } = null!;
    internal IReadOnlyList<(string Name, UploadTemplate Value)> Headers { get; init; } = null!;
    internal IReadOnlyList<(string Name, UploadTemplate Value)> Arguments { get; init; } = null!;
    internal UploadTemplate Link { get; init; } = null!;
    internal UploadTemplate? DeleteLink { get; init; }
    internal UploadTemplate? Error { get; init; }

    /// <exception cref="FormatException">Die Datei ist unbrauchbar, die Meldung nennt den Grund.</exception>
    public static UploadServer Parse(string text)
    {
        if (text.Length > MaxLength) throw new FormatException(T("Die Datei ist zu groß."));
        JsonDocument document;
        try { document = JsonDocument.Parse(text.TrimStart('\uFEFF'), new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }); }
        catch (JsonException) { throw new FormatException(T("Das ist keine gültige .sxcu-Datei.")); }
        using (document) return Read(document.RootElement);
    }

    private static UploadServer Read(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || Text(root, "RequestURL").Trim() is not { Length: > 0 } address)
            throw new FormatException(T("In der Datei steht keine Adresse zum Hochladen (RequestURL)."));
        // Bis ShareX 13.7.1 standen Platzhalter zwischen Dollarzeichen.
        var isOld = !Version.TryParse(Text(root, "Version"), out var version) || version <= new Version(13, 7, 1);
        var expressions = root.TryGetProperty("RegexList", out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Select(e => e.ToString()).ToList() : [];
        UploadTemplate Template(string value) => UploadTemplate.Parse(isOld ? Modernize(value, expressions) : value);
        UploadTemplate? Optional(string name) => Text(root, name) is { Length: > 0 } value ? Template(value) : null;
        List<(string, UploadTemplate)> Pairs(string name) => root.TryGetProperty(name, out var pairs) && pairs.ValueKind == JsonValueKind.Object
            ? [.. pairs.EnumerateObject().Select(p => (p.Name, Template(p.Value.ToString())))] : [];

        var method = Text(root, "RequestMethod").ToUpperInvariant() switch
        {
            "" or "POST" => HttpMethod.Post,
            "PUT" => HttpMethod.Put,
            "PATCH" => HttpMethod.Patch,
            var other => throw new FormatException(T("Mit der Methode {0} lässt sich nichts hochladen.", other)),
        };

        var target = Template(address.Contains("://") ? address : "https://" + address);
        if (target.UsesResponse) throw new FormatException(T("Die Adresse zum Hochladen ist fehlerhaft."));
        if (!Uri.TryCreate(target.Fill(new("bild.png"), Uri.EscapeDataString), UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http") || uri.UserInfo.Length > 0)
            throw new FormatException(T("Die Adresse zum Hochladen ist fehlerhaft."));

        var formName = Text(root, "FileFormName");
        var body = Text(root, "Body") switch
        {
            "" or "MultipartFormData" => "MultipartFormData",
            "None" when formName.Length > 0 => "MultipartFormData",
            "Binary" or "FormURLEncoded" or "JSON" => Text(root, "Body"),
            var other => throw new FormatException(T("Die Sendeart „{0}“ unterstützt dieser Client nicht.", other)),
        };
        var parameters = Pairs("Parameters");
        var arguments = Pairs("Arguments");
        var data = Optional("Data");
        var usesInput = parameters.Concat(arguments).Any(p => p.Item2.UsesInput) || data?.UsesInput == true;

        var types = Text(root, "DestinationType").Split([',', ' '], StringSplitOptions.RemoveEmptyEntries);
        var any = types is [] or ["None"];
        var takesFiles = body is "MultipartFormData" or "Binary" && (any && !usesInput || types.Contains("ImageUploader") || types.Contains("FileUploader"));
        // Ein Server für Dateien nimmt Text als Textdatei.
        var sendsInput = usesInput && (any || types.Contains("TextUploader"));
        var takesText = sendsInput || body is "Binary" && types.Contains("TextUploader") || takesFiles && (any || types.Contains("FileUploader"));
        if (!takesFiles && !takesText) throw new FormatException(T("Mit dieser Datei kann der Client weder Bilder noch Texte hochladen."));

        var server = new UploadServer
        {
            Name = CleanName(Text(root, "Name")) is { Length: > 0 } name ? name : uri.Host,
            Host = uri.IsDefaultPort ? uri.IdnHost : $"{uri.IdnHost}:{uri.Port}",
            IsEncrypted = uri.Scheme == "https",
            Method = method,
            Body = body,
            TakesImages = takesFiles,
            TakesText = takesText,
            SendsInput = sendsInput,
            Data = data,
            FormName = formName.Length > 0 ? formName : "file",
            Address = target,
            Parameters = parameters,
            Headers = Pairs("Headers"),
            Arguments = arguments,
            Link = Optional("URL") ?? UploadTemplate.Parse("{response}"),
            DeleteLink = Optional("DeletionURL"),
            Error = Optional("ErrorMessage"),
        };
        if (server.Parameters.Concat(server.Headers).Concat(server.Arguments).Any(p => p.Value.UsesResponse) || data?.UsesResponse == true)
            throw new FormatException(T("Die Datei nutzt die Antwort des Servers, bevor es eine gibt."));
        return server;
    }

    private static string Text(JsonElement root, string name) => root.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null ? value.ToString() : "";

    private static string CleanName(string name)
    {
        var clean = string.Concat(name.Where(c => !char.IsControl(c) && c is not (>= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069'))).Trim();
        return clean.Length > 60 ? clean[..60].TrimEnd() + "…" : clean;
    }

    [GeneratedRegex(@"\$(json|xml|regex|header|random|base64|select|prompt|inputbox|outputbox):([^$]*)\$|\$(response|responseurl|filename|input|prompt)\$", RegexOptions.IgnoreCase, 1000)]
    private static partial Regex OldPlaceholder();

    /// <summary>Übersetzt <c>$json:url$</c> in <c>{json:url}</c>. Enthält der Text keine solchen Stellen, gilt die neue Schreibweise.</summary>
    private static string Modernize(string text, List<string> expressions)
    {
        var matches = OldPlaceholder().Matches(text);
        if (matches.Count == 0) return text;
        var result = new StringBuilder();
        var last = 0;
        foreach (Match match in matches)
        {
            result.Append(Escape(text[last..match.Index]));
            last = match.Index + match.Length;
            var name = (match.Groups[1].Value + match.Groups[3].Value).ToLowerInvariant();
            var arguments = match.Groups[2].Value.Split('|');
            if (name == "regex")
            {
                // Hier steht nur die Nummer des Suchausdrucks, bei alten Dateien durch Komma von der Gruppe getrennt.
                var parts = match.Groups[2].Value.Split('|', ',');
                if (int.TryParse(parts[0], out var number) && number >= 1 && number <= expressions.Count) arguments = [expressions[number - 1], .. parts.Skip(1)];
            }
            result.Append('{').Append(name);
            if (match.Groups[1].Success) result.Append(':').AppendJoin('|', arguments.Select(Escape));
            result.Append('}');
        }
        return result.Append(Escape(text[last..])).ToString();

        static string Escape(string part) => Special().Replace(part, @"\$0");
    }

    [GeneratedRegex(@"[\\{}|]")]
    private static partial Regex Special();
}

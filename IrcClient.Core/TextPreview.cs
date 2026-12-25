using System.Text;
using System.Text.RegularExpressions;

namespace IrcClient.Core;

/// <summary>Erkennt Links auf Texte und bereitet deren Inhalt auf. Alles daran stammt von Fremden.</summary>
public static class TextPreview
{
    public const int MaxBytes = 256 * 1024;

    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "txt", "log", "md", "markdown", "cs", "py", "js", "ts", "json", "html", "htm", "xml", "xaml", "yaml", "yml", "toml", "ini", "conf",
        "sh", "bash", "ps1", "bat", "c", "h", "cpp", "hpp", "java", "kt", "go", "rs", "rb", "php", "lua", "tcl", "mrc", "sql", "diff", "patch", "css",
    };

    /// <summary>Die Dateiendung ohne Punkt, wenn sie nach Text aussieht, sonst "".</summary>
    public static string Extension(Uri link)
    {
        var extension = Path.GetExtension(link.AbsolutePath).TrimStart('.').ToLowerInvariant();
        return Extensions.Contains(extension) ? extension : "";
    }

    /// <summary>Ob der Link schon an sich auf einen Text deutet. HTML-Dateien gelten als Webseite.</summary>
    public static bool LooksLikeText(Uri link) => Extension(link) is not ("" or "html" or "htm") || PasteId(link) is not null;

    // dpaste zeigt unter dem Link eine Webseite, der Text selbst liegt unter derselben Adresse mit ".txt".
    private static string? PasteId(Uri link)
    {
        if (link.Host is not ("dpaste.com" or "www.dpaste.com")) return null;
        var id = link.AbsolutePath.Trim('/');
        if (id.EndsWith("-preview", StringComparison.Ordinal)) id = id[..^"-preview".Length];
        return id.Length is >= 5 and <= 20 && id.All(char.IsAsciiLetterOrDigit) ? id : null;
    }

    /// <summary>Unter welcher Adresse der reine Text liegen dürfte, sonst null.</summary>
    public static Uri? RawAddress(Uri link)
    {
        if (PasteId(link) is { } id) return new Uri($"https://dpaste.com/{id}.txt");
        // Zipline zeigt Textdateien unter /u/ oder /view/ als Seite und liefert sie unter /raw/.
        var parts = link.AbsolutePath.Split('/');
        if (parts.Length < 3 || parts[^2] is not ("u" or "view") || Extension(link) is "" or "html" or "htm") return null;
        parts[^2] = "raw";
        return new UriBuilder(link) { Path = string.Join('/', parts), Query = "" }.Uri;
    }

    public static bool IsTextType(string type) => type is "application/json" or "application/xml" or "application/x-yaml" or "application/yaml"
        or "application/javascript" or "application/x-sh" or "application/sql" or "application/toml"
        || (type.StartsWith("text/", StringComparison.Ordinal) && type is not "text/html");

    /// <summary>Text aus den Bytes, oder null, wenn es keiner ist.</summary>
    public static string? Decode(byte[] data, string? charset)
    {
        if (Array.IndexOf(data, (byte)0) >= 0) return null;
        Encoding encoding;
        try { encoding = Encoding.GetEncoding(charset?.Trim('"') ?? "utf-8"); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { encoding = Encoding.UTF8; }
        var text = Clean(encoding.GetString(data).TrimStart('\uFEFF'));
        return text.Length > 0 ? text : null;
    }

    /// <summary>Entfernt Steuerzeichen und solche, die die Leserichtung umdrehen: Angezeigter und kopierter Code müssen derselbe sein.</summary>
    public static string Clean(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (var c in text.ReplaceLineEndings("\n"))
            if (c == '\t') result.Append("    ");
            else if (c == '\n' || !(char.IsControl(c) || c is >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069')) result.Append(c);
        return result.ToString().TrimEnd('\n');
    }
}

public enum CodeToken { Plain, Keyword, Text, Number, Comment, Added, Removed }

public readonly record struct CodeSpan(string Text, CodeToken Token);

/// <summary>Grobes Einfärben von Code: Kommentare, Zeichenketten, Zahlen und häufige Schlüsselwörter.</summary>
public static partial class CodeColors
{
    private const int MaxLength = 60_000;

    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "abstract", "and", "as", "async", "await", "bool", "break", "case", "catch", "char", "class", "const", "continue", "def", "default", "do", "done",
        "double", "elif", "else", "elseif", "end", "enum", "except", "export", "extends", "false", "False", "fi", "final", "finally", "float", "fn",
        "for", "foreach", "from", "func", "function", "if", "implements", "import", "in", "int", "interface", "is", "lambda", "let", "long", "match",
        "namespace", "new", "nil", "None", "not", "null", "or", "package", "pass", "private", "proc", "protected", "pub", "public", "raise", "readonly",
        "record", "return", "sealed", "self", "static", "string", "struct", "switch", "then", "this", "throw", "true", "True", "try", "type", "typeof",
        "use", "using", "var", "virtual", "void", "while", "with", "yield",
        "SELECT", "FROM", "WHERE", "INSERT", "INTO", "UPDATE", "DELETE", "JOIN", "ON", "GROUP", "ORDER", "BY", "CREATE", "TABLE", "AND", "OR", "NOT", "NULL", "AS",
    };

    [GeneratedRegex(@"(?<comment>//[^\n]*|/\*.*?(\*/|$))|(?<text>""(\\.|[^""\\\n])*""|'(\\.|[^'\\\n])*')|(?<number>\b\d[\d_.a-fxA-FX]*)|(?<word>[A-Za-z_]\w*)", RegexOptions.Singleline, 500)]
    private static partial Regex SlashPattern();

    [GeneratedRegex(@"(?<comment>(?<![\w$])\#[^\n]*)|(?<text>""(\\.|[^""\\\n])*""|'(\\.|[^'\\\n])*')|(?<number>\b\d[\d_.a-fxA-FX]*)|(?<word>[A-Za-z_]\w*)", RegexOptions.None, 500)]
    private static partial Regex HashPattern();

    /// <param name="language">Dateiendung oder Name hinter ``` in Markdown.</param>
    public static IReadOnlyList<CodeSpan> Split(string code, string language)
    {
        language = language.Trim().ToLowerInvariant();
        if (code.Length > MaxLength || language is "" or "txt" or "text" or "log" or "md" or "markdown") return [new(code, CodeToken.Plain)];
        if (language is "diff" or "patch")
            return [.. code.Split('\n').Select((l, i) => new CodeSpan((i > 0 ? "\n" : "") + l,
                l.StartsWith('+') ? CodeToken.Added : l.StartsWith('-') ? CodeToken.Removed : l.StartsWith('@') ? CodeToken.Comment : CodeToken.Plain))];

        var pattern = language is "py" or "python" or "sh" or "bash" or "rb" or "ruby" or "yaml" or "yml" or "toml" or "ps1" or "tcl" or "ini" or "conf"
            ? HashPattern() : SlashPattern();
        var spans = new List<CodeSpan>();
        var done = 0;
        try
        {
            foreach (Match match in pattern.Matches(code))
            {
                var token = match.Groups["comment"].Success ? CodeToken.Comment : match.Groups["text"].Success ? CodeToken.Text
                    : match.Groups["number"].Success ? CodeToken.Number : Keywords.Contains(match.Value) ? CodeToken.Keyword : CodeToken.Plain;
                if (token == CodeToken.Plain) continue;
                if (match.Index > done) spans.Add(new(code[done..match.Index], CodeToken.Plain));
                spans.Add(new(match.Value, token));
                done = match.Index + match.Length;
            }
        }
        catch (RegexMatchTimeoutException) { return [new(code, CodeToken.Plain)]; }
        if (done < code.Length) spans.Add(new(code[done..], CodeToken.Plain));
        return spans;
    }
}

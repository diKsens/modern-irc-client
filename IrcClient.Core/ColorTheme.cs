using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace IrcClient.Core;

/// <summary>Ein Farbtheme. Farben sind 0xRRGGBB, fehlende Angaben werden aus den vorhandenen abgeleitet.</summary>
public sealed record ColorTheme(string Name, bool IsDark, int Background, int Panel, int Text, int Accent, int Link, int Mention, IReadOnlyList<int> Nicks)
{
    public const string Extension = ".json";

    public const int DefaultFontSize = 14, MinFontSize = 10, MaxFontSize = 24;

    /// <summary>Schriftart für den Chattext, leer für die des Systems.</summary>
    public string Font { get; init; } = "";

    /// <summary>Schriftgröße für den Chattext.</summary>
    public int FontSize { get; init; } = DefaultFontSize;

    private static readonly int[] DefaultNicks = [0xD94F47, 0xBF6C10, 0x8F7A00, 0x55902A, 0x178F74, 0x1788AD, 0x4480E0, 0x8A70E6, 0xB858D2, 0xD04E96];

    public static IReadOnlyList<ColorTheme> BuiltIn { get; } =
    [
        Create("mIRC Klassik", 0xFFFFFF, 0xE4E1DA, 0x000000, 0x00007F, link: 0x0000FC),
        Create("Sepia", 0xF6EEDD, 0xEBDFC6, 0x43362A, 0x9A5B22),
        Create("Solarized Hell", 0xFDF6E3, 0xEEE8D5, 0x4C5F66, 0x268BD2, nicks: [0xB58900, 0xCB4B16, 0xDC322F, 0xD33682, 0x6C71C4, 0x268BD2, 0x2AA198, 0x859900]),
        Create("Solarized Dunkel", 0x002B36, 0x073642, 0xA9B7B8, 0x268BD2, nicks: [0xB58900, 0xCB4B16, 0xDC322F, 0xD33682, 0x6C71C4, 0x268BD2, 0x2AA198, 0x859900]),
        Create("Nord", 0x2E3440, 0x3B4252, 0xE5E9F0, 0x88C0D0, nicks: [0xBF616A, 0xD08770, 0xEBCB8B, 0xA3BE8C, 0xB48EAD, 0x8FBCBB, 0x81A1C1, 0x5E81AC]),
        Create("Dracula", 0x282A36, 0x343746, 0xF8F8F2, 0xBD93F9, link: 0x8BE9FD, nicks: [0xFF5555, 0xFFB86C, 0xF1FA8C, 0x50FA7B, 0x8BE9FD, 0xBD93F9, 0xFF79C6]),
        Create("Gruvbox", 0x282828, 0x3C3836, 0xEBDBB2, 0xFABD2F, link: 0x83A598, nicks: [0xFB4934, 0xFE8019, 0xFABD2F, 0xB8BB26, 0x8EC07C, 0x83A598, 0xD3869B]),
        Create("Mitternacht", 0x0B1020, 0x141B31, 0xD6DEF5, 0x5B8CFF),
        Create("Terminal", 0x000000, 0x0C140C, 0x5BE37D, 0x2FBF55),
        Create("Hoher Kontrast", 0x000000, 0x1A1A1A, 0xFFFFFF, 0xFFD400, link: 0x66CCFF),
    ];

    private static ColorTheme Create(string name, int background, int panel, int text, int accent, int? link = null, int? mention = null, IReadOnlyList<int>? nicks = null) =>
        new ColorTheme(name, false, background, panel, text, accent, link ?? accent, mention ?? 0xFFB000, nicks is { Count: > 0 } ? nicks : DefaultNicks).MakeReadable();

    /// <summary>Hellt Text-, Link- und Nickfarben auf oder dunkelt sie ab, bis sie lesbar sind, und ersetzt eine unlesbare Seitenleiste.</summary>
    public ColorTheme MakeReadable()
    {
        var text = Readable(Text, Background, 4.5);
        // Passt die Seitenleiste nicht zum Text, etwa nach einem Wechsel von dunkel auf hell, wird sie aus dem Hintergrund abgeleitet.
        var panel = Contrast(text, Panel) >= 4.5 ? Panel : Mix(Background, text, 0.07) is var mixed && Contrast(text, mixed) >= 4.5 ? mixed : Background;
        return this with
        {
            IsDark = Luminance(Background) < 0.18,
            Panel = panel,
            Text = text,
            Link = Readable(Link, Background, 4.5),
            Nicks = [.. Nicks.Select(n => Readable(n, Background, 3.5))],
        };
    }

    /// <summary>Das Theme als Datei, wie <see cref="Parse"/> sie liest.</summary>
    public string ToJson()
    {
        static string Hex(int color) => $"#{color:X6}";
        var values = new JsonObject
        {
            ["name"] = Name,
            ["background"] = Hex(Background),
            ["panel"] = Hex(Panel),
            ["text"] = Hex(Text),
            ["accent"] = Hex(Accent),
            ["link"] = Hex(Link),
            ["mention"] = Hex(Mention),
            ["nicks"] = new JsonArray([.. Nicks.Select(n => (JsonNode)Hex(n))]),
        };
        if (Font.Length > 0) values["font"] = Font;
        if (FontSize != DefaultFontSize) values["fontSize"] = FontSize;
        // Umlaute und Ähnliches bleiben lesbar, damit man die Datei weiter von Hand bearbeiten kann.
        return values.ToJsonString(new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }

    /// <summary>Liest ein Theme. Fehler kommen als FormatException mit verständlichem Text.</summary>
    /// <param name="readable">Der Editor braucht die Farben so, wie sie in der Datei stehen.</param>
    public static ColorTheme Parse(string json, string fallbackName, bool readable = true)
    {
        try
        {
            using var document = JsonDocument.Parse(json, new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new FormatException(T("Die Datei enthält kein Theme."));

            int? Optional(string key) => root.TryGetProperty(key, out var value) ? ParseColor(value, key) : null;
            int Required(string key) => Optional(key) ?? throw new FormatException(T("\"{0}\" fehlt.", key));

            var background = Required("background");
            var text = Required("text");
            var name = root.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()!.Trim() : "";
            var nicks = root.TryGetProperty("nicks", out var list) && list.ValueKind == JsonValueKind.Array
                ? list.EnumerateArray().Select(c => ParseColor(c, "nicks")).ToList() : null;
            var font = root.TryGetProperty("font", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString()!.Trim() : "";
            var size = DefaultFontSize;
            if (root.TryGetProperty("fontSize", out var s))
                size = s.ValueKind == JsonValueKind.Number && s.TryGetDouble(out var number) ? (int)Math.Round(Math.Clamp(number, MinFontSize, MaxFontSize))
                    : throw new FormatException(T("\"fontSize\" braucht eine Zahl wie 14."));
            var accent = Optional("accent") ?? 0x4480E0;
            var theme = new ColorTheme(name.Length > 0 ? name : fallbackName, Luminance(background) < 0.18, background, Optional("panel") ?? Mix(background, text, 0.07), text,
                accent, Optional("link") ?? accent, Optional("mention") ?? 0xFFB000, nicks is { Count: > 0 } ? nicks : DefaultNicks) { Font = font, FontSize = size };
            return readable ? theme.MakeReadable() : theme;
        }
        catch (JsonException ex)
        {
            throw new FormatException(T("Kein gültiges JSON in Zeile {0}.", ex.LineNumber + 1));
        }
    }

    /// <summary>Liest alle Themes eines Ordners. Fehlerhafte Dateien landen in <paramref name="errors"/>.</summary>
    public static List<ColorTheme> LoadFolder(string folder, out List<string> errors)
    {
        errors = [];
        var themes = new List<ColorTheme>();
        if (!Directory.Exists(folder)) return themes;
        foreach (var file in Directory.EnumerateFiles(folder, "*" + Extension).Order(StringComparer.OrdinalIgnoreCase))
        {
            try { themes.Add(Parse(File.ReadAllText(file), Path.GetFileNameWithoutExtension(file))); }
            catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
            {
                errors.Add($"{Path.GetFileName(file)}: {ex.Message}");
            }
        }
        return themes;
    }

    /// <summary>Sucht die Datei, aus der das Theme mit diesem Namen stammt.</summary>
    public static (string Path, ColorTheme Theme)? Find(string folder, string name)
    {
        if (!Directory.Exists(folder)) return null;
        foreach (var file in Directory.EnumerateFiles(folder, "*" + Extension).Order(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var theme = Parse(File.ReadAllText(file), Path.GetFileNameWithoutExtension(file), readable: false);
                if (theme.Name == name) return (file, theme);
            }
            catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException) { }
        }
        return null;
    }

    /// <summary>
    /// Speichert das Theme im Ordner. <paramref name="path"/> ist die bisherige Datei, ohne sie entsteht eine neue,
    /// die keine vorhandene überschreibt. Der alte Inhalt bleibt mit der Endung .alt erhalten.
    /// </summary>
    public string Save(string folder, string? path = null)
    {
        Directory.CreateDirectory(folder);
        if (path is null)
        {
            var stem = new string([.. Name.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-')]).Trim('-');
            if (stem.Length == 0) stem = "theme";
            if (stem.Length > 60) stem = stem[..60];
            path = Path.Combine(folder, stem + Extension);
            for (var i = 2; File.Exists(path); i++) path = Path.Combine(folder, $"{stem}-{i}{Extension}");
        }
        else if (File.Exists(path)) File.Copy(path, path + ".alt", overwrite: true);
        File.WriteAllText(path, ToJson());
        return path;
    }

    private static int ParseColor(JsonElement value, string key)
    {
        var text = value.ValueKind == JsonValueKind.String ? value.GetString()!.Trim() : "";
        return text.Length == 7 && text[0] == '#' && int.TryParse(text.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var color)
            ? color : throw new FormatException(T("\"{0}\" braucht eine Farbe wie #2E3440.", key));
    }

    // ---- Farbrechnung nach WCAG ----

    /// <summary>Verschiebt eine Farbe nur so weit in Richtung Weiß oder Schwarz, bis sie auf dem Grund lesbar ist.</summary>
    public static int Readable(int color, int background, double contrast)
    {
        var target = Contrast(0xFFFFFF, background) > Contrast(0, background) ? 0xFFFFFF : 0;
        for (var step = 0; step <= 20; step++)
            if (Mix(color, target, step / 20.0) is var mixed && Contrast(mixed, background) >= contrast) return mixed;
        return target;
    }

    public static int Mix(int from, int to, double amount)
    {
        int Channel(int shift) => (int)Math.Round(((from >> shift) & 0xFF) * (1 - amount) + ((to >> shift) & 0xFF) * amount) << shift;
        return Channel(16) | Channel(8) | Channel(0);
    }

    public static double Contrast(int a, int b)
    {
        var (x, y) = (Luminance(a), Luminance(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    private static double Luminance(int color)
    {
        double Channel(int shift)
        {
            var value = ((color >> shift) & 0xFF) / 255.0;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(16) + 0.7152 * Channel(8) + 0.0722 * Channel(0);
    }
}

using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace IrcClient.Core;

/// <summary>
/// Alle sichtbaren Texte. Im Code steht der deutsche Wortlaut, er ist zugleich der Schlüssel.
/// Jede weitere Sprache ist eine Datei unter <c>Languages/</c>; fehlt dort ein Text, erscheint der deutsche.
/// </summary>
/// <remarks>Die Sprache wird einmal beim Start gesetzt, bevor die ersten Texte gelesen werden.</remarks>
public static class Texts
{
    private const string Source = "de";
    private const string Fallback = "en";
    private const string Prefix = "Languages.";

    private static Dictionary<string, string> _texts = [];

    public static string Language { get; private set; } = Source;

    /// <summary>Für Zahlen, Datum und Uhrzeit.</summary>
    public static CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo("de-DE");

    /// <summary>Alle mitgelieferten Sprachen mit ihrem eigenen Namen.</summary>
    public static IReadOnlyList<(string Code, string Name)> Available { get; } =
    [
        (Source, "Deutsch"),
        .. typeof(Texts).Assembly.GetManifestResourceNames().Where(n => n.StartsWith(Prefix, StringComparison.Ordinal)).Order()
            .Select(n => n[Prefix.Length..^".json".Length])
            .Select(code => (code, Load(code)["$name"])),
    ];

    /// <summary>Die Sprache, die zum System passt. Ist sie nicht dabei, Englisch.</summary>
    public static string Match(CultureInfo system) =>
        Available.Any(l => l.Code == system.TwoLetterISOLanguageName) ? system.TwoLetterISOLanguageName : Fallback;

    /// <param name="code">Kürzel wie <c>en</c>, leer für die Sprache des Systems.</param>
    public static void Use(string? code)
    {
        var system = CultureInfo.CurrentCulture;
        if (string.IsNullOrEmpty(code) || Available.All(l => l.Code != code)) code = Match(CultureInfo.CurrentUICulture);
        Language = code;
        _texts = code == Source ? [] : Load(code);
        // Wer Englisch wählt und auf britisches Format gestellt ist, behält es.
        Culture = system.TwoLetterISOLanguageName == code ? system
            : CultureInfo.GetCultureInfo(code == Source ? "de-DE" : _texts.GetValueOrDefault("$culture", code));
    }

    public static string T(string text) => _texts.GetValueOrDefault(text, text);

    public static string T(string text, params object?[] args) => string.Format(Culture, T(text), args);

    /// <summary>Einzahl oder Mehrzahl. Die Zahl steht als <c>{0}</c> zur Verfügung.</summary>
    public static string N(long count, string one, string many) => T(count == 1 ? one : many, count);

    internal static Dictionary<string, string> Load(string code)
    {
        using var stream = typeof(Texts).Assembly.GetManifestResourceStream($"{Prefix}{code}.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
    }
}

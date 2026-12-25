using System.Globalization;

namespace IrcClient.Core;

/// <param name="Group">Kategorie, siehe <see cref="Emojis.Groups"/>.</param>
/// <param name="Code">Englischer Kurzname wie "thumbsup", kann leer sein.</param>
public sealed record Emoji(int Group, string Text, string Name, string Code, string[] Tags)
{
    /// <summary>Länderflaggen, für die Windows keine Bilder mitbringt.</summary>
    public bool IsCountryFlag => Text.StartsWith("🏴\U000E0067", StringComparison.Ordinal) || (Text.Length >= 2 && char.IsSurrogatePair(Text, 0) && char.ConvertToUtf32(Text, 0) is >= 0x1F1E6 and <= 0x1F1FF);
}

/// <summary>Emojis mit Namen in der eingestellten Sprache, sonst auf Englisch. Quelle: emojibase-data, siehe THIRD-PARTY-NOTICES.md.</summary>
/// <remarks>Zusammengesetzte Emojis wie 🐈‍⬛ fehlen, weil Uno sie als zwei Bilder zeichnet. Neuer als Emoji 14 kennen ältere Systeme nicht.</remarks>
public static class Emojis
{
    private static readonly Lazy<IReadOnlyList<Emoji>> Loaded = new(Load);

    public static IReadOnlyList<Emoji> All => Loaded.Value;

    public static IReadOnlyList<(int Id, string Name, string Icon)> Groups { get; } =
    [
        (0, T("Smileys und Gefühle"), "😀"), (1, T("Menschen und Körper"), "👋"), (3, T("Tiere und Natur"), "🐻"), (4, T("Essen und Trinken"), "🍎"),
        (5, T("Reisen und Orte"), "🚗"), (6, T("Aktivitäten"), "⚽"), (7, T("Gegenstände"), "💡"), (8, T("Symbole"), "❤️"), (9, T("Flaggen"), "🏁"),
    ];

    /// <summary>Beste Treffer zuerst: Name oder Kurzname, dann Stichwörter, dann Treffer mitten im Namen.</summary>
    public static IEnumerable<Emoji> Search(string query, bool prefixOnly = false)
    {
        query = query.Trim();
        if (query.Length == 0) return [];
        return All.Select(e => (Emoji: e, Rank: Rank(e, query))).Where(r => r.Rank > 0 && (!prefixOnly || r.Rank > 1)).OrderByDescending(r => r.Rank).Select(r => r.Emoji);
    }

    /// <summary>Trennt Emojis vom übrigen Text, damit sie in einer eigenen Schrift erscheinen können.</summary>
    public static IEnumerable<(string Text, bool IsEmoji)> Separate(string text)
    {
        var start = 0;
        var inEmoji = false;
        for (var i = 0; i < text.Length;)
        {
            var length = StringInfo.GetNextTextElementLength(text.AsSpan(i));
            var element = text.AsSpan(i, length);
            // Die Zusatzzeichen 1F000 bis 1FFFF, oder ausdrücklich als Bild verlangte Zeichen wie ❤️.
            var isEmoji = element[0] is >= '\uD83C' and <= '\uD83F' || element.Contains('\uFE0F');
            if (isEmoji != inEmoji)
            {
                if (i > start) yield return (text[start..i], inEmoji);
                start = i;
                inEmoji = isEmoji;
            }
            i += length;
        }
        if (start < text.Length) yield return (text[start..], inEmoji);
    }

    private static int Rank(Emoji emoji, string query)
    {
        if (Same(emoji.Name, query) || Same(emoji.Code, query)) return 5;
        if (Starts(emoji.Name, query) || Starts(emoji.Code, query)) return 4;
        if (emoji.Tags.Any(t => Same(t, query))) return 3;
        if (emoji.Tags.Any(t => Starts(t, query)) || emoji.Name.Split(' ', '-').Any(w => Starts(w, query))) return 2;
        return emoji.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
    }

    private static bool Same(string text, string query) => text.Equals(query, StringComparison.OrdinalIgnoreCase);

    private static bool Starts(string text, string query) => text.StartsWith(query, StringComparison.OrdinalIgnoreCase);

    private static List<Emoji> Load()
    {
        var file = Texts.Language == "de" ? "emoji.tsv" : "emoji.en.tsv";
        using var reader = new StreamReader(typeof(Emojis).Assembly.GetManifestResourceStream(file)!);
        var result = new List<Emoji>();
        while (reader.ReadLine() is { } line)
            if (line.Split('\t') is [var group, var text, var name, var code, var tags])
                result.Add(new(int.Parse(group), text, name, code, tags.Split(", ", StringSplitOptions.RemoveEmptyEntries)));
        return result;
    }
}

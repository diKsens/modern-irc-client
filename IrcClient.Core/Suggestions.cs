namespace IrcClient.Core;

public sealed record Suggestion(string Title, string Detail, string Insert, string Icon = "");

/// <summary>Vorschläge für das Wort vor der Einfügemarke.</summary>
/// <param name="Start">Beginn des Wortes, das ein Vorschlag ersetzt.</param>
/// <param name="AcceptsEnter">Ob Enter den ersten Vorschlag übernimmt, statt die Nachricht zu senden.</param>
public sealed record SuggestionList(int Start, int Length, bool AcceptsEnter, IReadOnlyList<Suggestion> Items)
{
    private const int MaxItems = 8;

    /// <param name="nicks">Zuletzt aktive Nutzer zuerst.</param>
    public static SuggestionList? For(string text, int caret, Func<IEnumerable<string>> nicks, Func<IEnumerable<string>> channels, Func<IEnumerable<string>> aliases)
    {
        caret = Math.Clamp(caret, 0, text.Length);
        var start = caret == 0 ? 0 : text.LastIndexOfAny([' ', '\r', '\n'], caret - 1) + 1;
        var word = text[start..caret];
        if (word.Length == 0) return null;
        var rest = word[1..];

        List<Suggestion> items;
        switch (word[0])
        {
            case '/' when start == 0 && !rest.StartsWith('/') && !rest.StartsWith('!'):
                var own = aliases().ToList();
                if (own.Concat(QuickFind.Commands.Select(c => c.Name)).Contains(rest, StringComparer.OrdinalIgnoreCase)) return null; // Fertig getippt.
                items = [.. QuickFind.Commands.Where(c => Starts(c.Name, rest) && !own.Contains(c.Name, StringComparer.OrdinalIgnoreCase))
                    .Select(c => new Suggestion($"/{c.Name} {c.Usage}".TrimEnd(), c.Description, c.Usage.Length > 0 ? $"/{c.Name} " : $"/{c.Name}"))
                    .Concat(own.Where(a => Starts(a, rest)).Select(a => new Suggestion($"/{a}", T("Eigener Alias"), $"/{a} ")))];
                break;
            case '@':
                items = [.. nicks().Where(n => Starts(n, rest)).Distinct(StringComparer.OrdinalIgnoreCase).Select(n => new Suggestion(n, "", start == 0 ? $"{n}: " : $"{n} "))];
                break;
            case '#' when rest.Length > 0:
                var known = channels().ToList();
                if (known.Contains(word, StringComparer.OrdinalIgnoreCase)) return null;
                items = [.. known.Where(c => Starts(c, word)).Distinct(StringComparer.OrdinalIgnoreCase).Select(c => new Suggestion(c, T("Channel"), $"{c} "))];
                break;
            // Smileys wie :D oder :pp sollen Smileys bleiben.
            case ':' when rest.Length >= 2 && char.IsLower(rest[0]) && rest.All(c => char.IsLetterOrDigit(c) || c is '_' or '-'):
                items = [.. Emojis.Search(rest, prefixOnly: true).Select(e => new Suggestion(e.Name, e.Code.Length > 0 ? $":{e.Code}" : "", $"{e.Text} ", e.Text))];
                break;
            default: return null;
        }
        if (items.Count == 0) return null;
        return new(start, word.Length, word[0] is '@' or ':', items.Count > MaxItems ? items[..MaxItems] : items);
    }

    public (string Text, int Caret) Apply(string text, Suggestion item)
    {
        var after = text[(Start + Length)..];
        if (after.StartsWith(' ')) after = after[1..];
        return (text[..Start] + item.Insert + after, Start + item.Insert.Length);
    }

    private static bool Starts(string text, string prefix) => text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
}

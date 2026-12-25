using System.Globalization;
using System.Text.RegularExpressions;

namespace IrcClient.Core;

/// <summary>Eine Reaktion unter einer Nachricht.</summary>
public sealed record Reaction(string Emoji, IReadOnlyList<string> Nicks);

/// <param name="Quote">Anfang der ursprünglichen Nachricht, so wie er im Text steht.</param>
public sealed record ReplyInfo(string Nick, string Quote, string Body);

/// <summary>
/// Antworten als gewöhnlicher Text, den jeder andere Client lesbar anzeigt: <c>↩ anna "Guten Morgen": Hallo!</c>
/// </summary>
/// <remarks>Eigene Funktionen dürfen klassischen Clients keine zusätzlichen Zeilen schicken. Reaktionen laufen deshalb über <see cref="IrcSession.ReactAsync"/>.</remarks>
public static partial class Embedded
{
    private const int QuoteLength = 30; // Sichtbare Zeichen

    [GeneratedRegex("^↩ (?<nick>[^ \"]+) \"(?<quote>[^\"]+)\": (?<body>.+)$")]
    private static partial Regex ReplyPattern();

    public static string FormatReply(ChatLine target, string text) => $"↩ {target.Nick} \"{Quote(target.Text)}\": {text}";

    public static ReplyInfo? ParseReply(string text) =>
        ReplyPattern().Match(text) is { Success: true } m ? new(m.Groups["nick"].Value, m.Groups["quote"].Value, m.Groups["body"].Value) : null;

    /// <summary>Ob man auf die Zeile antworten kann.</summary>
    public static bool CanAnswer(ChatLine line) => line.Kind is LineKind.Message or LineKind.OwnMessage or LineKind.Action && Quote(line.Text).Length > 0;

    /// <summary>Der wiedererkennbare Anfang einer Nachricht, ohne Farben und ohne Zitat darin.</summary>
    internal static string Quote(string text)
    {
        text = ParseReply(text)?.Body ?? text;
        text = string.Join(' ', IrcText.Strip(text).Replace('"', '\'').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var info = new StringInfo(text);
        return info.LengthInTextElements <= QuoteLength ? text : info.SubstringByTextElements(0, QuoteLength).TrimEnd() + "…";
    }
}

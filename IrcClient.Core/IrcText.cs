using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace IrcClient.Core;

/// <param name="Foreground">mIRC-Farbnummer oder null für die Standardfarbe.</param>
public readonly record struct TextStyle(
    bool Bold, bool Italic, bool Underline, bool Strikethrough, bool Reverse, int? Foreground, int? Background);

public readonly record struct TextSegment(string Text, TextStyle Style, Uri? Link);

/// <summary>mIRC-Steuerzeichen, Links und das Aufteilen langer Nachrichten.</summary>
public static partial class IrcText
{
    public const char Bold = '\x02', Color = '\x03', HexColor = '\x04', Reset = '\x0F', Monospace = '\x11',
        Reverse = '\x16', Italic = '\x1D', Strikethrough = '\x1E', Underline = '\x1F';

    // Im Eingabefeld steht für jedes Steuerzeichen ein lesbares Symbol. Ein Zeichen für ein Zeichen, damit die Einfügemarke stimmt.
    private const string Codes = "\x02\x1D\x1F\x1E\x03\x0F\x16\x11\x04", Symbols = "ⒷⒾⓊⓈⒸⓄⓇⓂⒽ";

    /// <summary>Macht die Steuerzeichen für das Eingabefeld sichtbar.</summary>
    public static string ToInput(string text) => Swap(text, Codes, Symbols);

    /// <summary>Macht aus den Symbolen des Eingabefelds wieder Steuerzeichen.</summary>
    public static string FromInput(string text) => Swap(text, Symbols, Codes);

    private static string Swap(string text, string from, string to) => string.Create(text.Length, text, (result, source) =>
    {
        for (var i = 0; i < source.Length; i++)
            result[i] = from.IndexOf(source[i]) is var index and >= 0 ? to[index] : source[i];
    });

    [GeneratedRegex(@"https?://[^\s<>""\x00-\x1F]+", RegexOptions.IgnoreCase)]
    private static partial Regex LinkPattern();

    public static IReadOnlyList<TextSegment> Parse(string text)
    {
        var segments = new List<TextSegment>();
        var style = new TextStyle();
        var run = new StringBuilder();

        for (var i = 0; i < text.Length; i++)
        {
            var next = style;
            switch (text[i])
            {
                case Bold: next = style with { Bold = !style.Bold }; break;
                case Italic: next = style with { Italic = !style.Italic }; break;
                case Underline: next = style with { Underline = !style.Underline }; break;
                case Strikethrough: next = style with { Strikethrough = !style.Strikethrough }; break;
                case Reverse: next = style with { Reverse = !style.Reverse }; break;
                case Reset: next = default; break;
                case Color:
                    if (ReadNumber(text, ref i) is { } foreground)
                    {
                        next = style with { Foreground = Known(foreground) };
                        if (i + 2 < text.Length && text[i + 1] == ',' && char.IsAsciiDigit(text[i + 2]))
                        {
                            i++;
                            next = next with { Background = Known(ReadNumber(text, ref i)!.Value) };
                        }
                    }
                    else next = style with { Foreground = null, Background = null };
                    break;
                case HexColor:
                    for (var digits = 0; digits < 6 && i + 1 < text.Length && char.IsAsciiHexDigit(text[i + 1]); digits++) i++;
                    break;
                // Richtungszeichen könnten einen Link anders aussehen lassen, als er ist.
                case >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069': break;
                case < ' ' and not '\t': break; // Monospace und sonstige Steuerzeichen nicht anzeigen
                default: run.Append(text[i]); continue;
            }

            if (next != style)
            {
                Flush();
                style = next;
            }
        }

        Flush();
        return segments;

        void Flush()
        {
            if (run.Length == 0) return;
            AddWithLinks(segments, run.ToString(), style);
            run.Clear();
        }
    }

    public static string Strip(string text) => string.Concat(Parse(text).Select(s => s.Text));

    private static int? Known(int color) => color is >= 0 and <= 15 ? color : null;

    private static int? ReadNumber(string text, ref int i)
    {
        int? value = null;
        for (var digits = 0; digits < 2 && i + 1 < text.Length && char.IsAsciiDigit(text[i + 1]); digits++)
            value = (value ?? 0) * 10 + (text[++i] - '0');
        return value;
    }

    private static void AddWithLinks(List<TextSegment> segments, string text, TextStyle style)
    {
        var position = 0;
        foreach (Match match in LinkPattern().Matches(text))
        {
            var url = match.Value.TrimEnd('.', ',', ';', ':', '!', '?', '\'');
            if (url.EndsWith(')') && !url.Contains('(')) url = url[..^1];
            if (!Uri.TryCreate(url, UriKind.Absolute, out var link)) continue;

            if (match.Index > position) segments.Add(new(text[position..match.Index], style, null));
            segments.Add(new(url, style, link));
            position = match.Index + url.Length;
        }
        if (position < text.Length) segments.Add(new(text[position..], style, null));
    }

    /// <summary>Teilt Text so auf, dass jeder Teil höchstens <paramref name="maxBytes"/> UTF-8-Bytes hat.</summary>
    public static IEnumerable<string> Split(string text, int maxBytes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxBytes, 4);
        var start = 0;
        while (start < text.Length)
        {
            var end = start;
            var bytes = 0;
            var lastSpace = -1;
            while (end < text.Length)
            {
                // Zusammengesetzte Zeichen wie Familien-Emojis bleiben ganz, solange sie überhaupt in eine Zeile passen.
                var consumed = StringInfo.GetNextTextElementLength(text.AsSpan(end));
                var size = Encoding.UTF8.GetByteCount(text.AsSpan(end, consumed));
                if (size > maxBytes)
                {
                    Rune.DecodeFromUtf16(text.AsSpan(end), out var rune, out consumed);
                    size = rune.Utf8SequenceLength;
                }
                if (bytes + size > maxBytes) break;
                if (text[end] == ' ') lastSpace = end;
                bytes += size;
                end += consumed;
            }

            if (end < text.Length && lastSpace > start)
            {
                yield return text[start..lastSpace];
                start = lastSpace + 1;
            }
            else
            {
                yield return text[start..end];
                start = end;
            }
        }
    }

    public static bool Mentions(string text, string nick)
    {
        if (nick.Length == 0) return false;
        var plain = Strip(text);
        for (var i = 0; (i = plain.IndexOf(nick, i, StringComparison.OrdinalIgnoreCase)) >= 0; i++)
        {
            var before = i == 0 || !IsNickChar(plain[i - 1]);
            var after = i + nick.Length == plain.Length || !IsNickChar(plain[i + nick.Length]);
            if (before && after) return true;
        }
        return false;
    }

    private static bool IsNickChar(char c) => char.IsLetterOrDigit(c) || "[]\\`_^{|}-".Contains(c);
}

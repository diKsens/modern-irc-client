using System.Text.RegularExpressions;

namespace IrcClient.Core;

public enum BlockKind { Paragraph, Heading, Item, Quote, Code, Rule }

/// <param name="Level">Bei Überschriften 1 bis 6, bei Listen die Einrückung.</param>
/// <param name="Marker">Bei Listen das Aufzählungszeichen, bei Code die Sprache.</param>
public sealed record Block(BlockKind Kind, string Text, int Level = 0, string Marker = "");

[Flags]
public enum SpanStyle { None = 0, Bold = 1, Italic = 2, Code = 4, Image = 8 }

/// <param name="Link">Nur http und https, sonst null.</param>
public sealed record MarkdownSpan(string Text, SpanStyle Style = SpanStyle.None, Uri? Link = null);

/// <summary>Das Nötigste aus Markdown. HTML bleibt Text, und Bilder werden nie geladen, sondern nur als Link gezeigt.</summary>
public static partial class Markdown
{
    public static IReadOnlyList<Block> Parse(string text)
    {
        var blocks = new List<Block>();
        var paragraph = new List<string>();
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                End();
                var code = new List<string>();
                while (++i < lines.Length && !lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal)) code.Add(lines[i]);
                blocks.Add(new(BlockKind.Code, string.Join('\n', code), Marker: trimmed.Trim('`', ' ')));
            }
            else if (trimmed.Length == 0) End();
            else if (trimmed.TrimEnd() is "---" or "***" or "___") Add(new(BlockKind.Rule, ""));
            else if (trimmed.IndexOf(' ') is var hashes and >= 1 and <= 6 && trimmed[..hashes].All(c => c == '#'))
                Add(new(BlockKind.Heading, trimmed[hashes..].Trim(), hashes));
            else if (trimmed[0] == '>') Add(new(BlockKind.Quote, trimmed[1..].TrimStart()));
            else if (ItemPattern().Match(line) is { Success: true } item)
                Add(new(BlockKind.Item, item.Groups[3].Value, Math.Min(item.Groups[1].Length / 2, 4), item.Groups[2].Value is "-" or "*" or "+" ? "•" : item.Groups[2].Value));
            else paragraph.Add(trimmed);
        }
        End();
        return blocks;

        void Add(Block block)
        {
            End();
            blocks.Add(block);
        }

        void End()
        {
            if (paragraph.Count > 0) blocks.Add(new(BlockKind.Paragraph, string.Join(' ', paragraph)));
            paragraph.Clear();
        }
    }

    public static IReadOnlyList<MarkdownSpan> Inline(string text)
    {
        var spans = new List<MarkdownSpan>();
        var done = 0;
        try
        {
            foreach (Match m in InlinePattern().Matches(text))
            {
                if (m.Index > done) spans.Add(new(text[done..m.Index]));
                done = m.Index + m.Length;
                if (m.Groups["code"].Success) spans.Add(new(m.Groups["code"].Value, SpanStyle.Code));
                else if (m.Groups["bold"].Success) spans.Add(new(m.Groups["bold"].Value, SpanStyle.Bold));
                else if (m.Groups["italic"].Success) spans.Add(new(m.Groups["italic"].Value, SpanStyle.Italic));
                else if (m.Groups["url"].Success) spans.Add(Linked(m.Groups["label"].Value, m.Groups["url"].Value, m.Groups["bang"].Length > 0));
                else spans.Add(Linked(m.Value, m.Value, image: false));
            }
        }
        catch (RegexMatchTimeoutException) { return [new(text)]; }
        if (done < text.Length) spans.Add(new(text[done..]));
        return spans;
    }

    // Die Beschriftung kann etwas anderes behaupten als das Ziel, deshalb steht das Ziel dabei.
    private static MarkdownSpan Linked(string label, string url, bool image)
    {
        var link = Uri.TryCreate(url, UriKind.Absolute, out var address) && address.Scheme is "http" or "https" && address.UserInfo.Length == 0 ? address : null;
        var shown = label.Length == 0 || label == url ? url : link is null ? $"{label} ({url})" : $"{label} ({link.IdnHost})";
        return new(shown, image ? SpanStyle.Image : SpanStyle.None, link);
    }

    [GeneratedRegex(@"^(\s*)([-*+]|\d{1,3}\.)\s+(.*)$", RegexOptions.None, 500)]
    private static partial Regex ItemPattern();

    [GeneratedRegex(@"`(?<code>[^`]+)`|\*\*(?<bold>[^*]+)\*\*|(?<![\w*])\*(?<italic>[^*\s][^*]*)\*(?![\w*])|(?<bang>!?)\[(?<label>[^\]]{0,300})\]\((?<url>[^)\s]{1,1000})[^)]{0,200}\)|https?://[^\s<>""')\]]+", RegexOptions.None, 500)]
    private static partial Regex InlinePattern();
}

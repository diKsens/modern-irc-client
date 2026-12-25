using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;

namespace IrcClient;

/// <summary>Karte und große Ansicht für geteilte Texte. Der Inhalt wird nur dargestellt.</summary>
internal static class TextViews
{
    private const int CardLines = 10, CardColumns = 140, ViewLines = 3000, LinesPerBlock = 100;
    // Uno löst unter Linux keine Liste von Schriften auf, deshalb je System genau eine.
    private static readonly FontFamily Mono = new(OperatingSystem.IsWindows() ? "Consolas" : "DejaVu Sans Mono");
    // Mittlere Töne, die auf hellen und dunklen Themes lesbar sind.
    private static readonly Brush Keyword = Color(0x3B, 0x8E, 0xEA), Literal = Color(0xC0, 0x7A, 0x3E), Number = Color(0x9B, 0x6F, 0xD0),
        Comment = Color(0x5E, 0x9A, 0x4E), Removed = Color(0xD1, 0x55, 0x55), CodeBack = new SolidColorBrush(ColorHelper.FromArgb(0x22, 0x80, 0x80, 0x80));

    private static Brush Color(byte r, byte g, byte b) => new SolidColorBrush(ColorHelper.FromArgb(0xFF, r, g, b));

    public static FrameworkElement Card(Preview preview)
    {
        var lines = preview.Text.Split('\n');
        var panel = new StackPanel { Padding = new(12, 8, 12, 10), Spacing = 4, MaxWidth = 560 };
        var count = preview.Truncated ? T("Anfang eines großen Textes") : N(lines.Length, "eine Zeile", "{0} Zeilen");
        panel.Children.Add(new TextBlock { Text = $"{preview.Title} · {preview.Site} · {count}", FontSize = 12, Opacity = 0.65, TextTrimming = TextTrimming.CharacterEllipsis });
        // Sehr lange Zeilen würden die Karte beliebig hoch machen.
        var start = string.Join('\n', lines.Take(CardLines).Select(l => l.Length > CardColumns ? l[..CardColumns] + "…" : l));
        var body = Body(start, preview.Description, links: false);
        body.MaxHeight = 240;
        panel.Children.Add(body);
        if (lines.Length > CardLines || preview.Truncated) panel.Children.Add(new TextBlock { Text = T("Anklicken zeigt den ganzen Text"), FontSize = 12, Opacity = 0.65 });
        return panel;
    }

    public static ContentDialog Dialog(Preview preview, XamlRoot root)
    {
        var lines = preview.Text.Split('\n');
        var content = new StackPanel { Spacing = 8, Padding = new(0, 0, 12, 0) };
        content.Children.Add(new TextBlock { Text = preview.Link.AbsoluteUri, FontSize = 12, Opacity = 0.65, TextWrapping = TextWrapping.Wrap });
        content.Children.Add(Body(string.Join('\n', lines.Take(ViewLines)), preview.Description, links: true));
        if (preview.Truncated || lines.Length > ViewLines)
            content.Children.Add(new TextBlock { Text = T("Hier endet die Ansicht. Den Rest zeigt der Browser."), FontSize = 12, Opacity = 0.65, TextWrapping = TextWrapping.Wrap });

        var dialog = new ContentDialog
        {
            Title = preview.Title,
            Content = new ScrollViewer { Content = content, Width = Math.Min(760, Math.Max(320, root.Size.Width - 100)), HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
            PrimaryButtonText = T("Kopieren"),
            SecondaryButtonText = T("Im Browser öffnen"),
            CloseButtonText = T("Schließen"),
        };
        dialog.Resources["ContentDialogMaxWidth"] = 840d;
        dialog.PrimaryButtonClick += (_, args) =>
        {
            args.Cancel = true; // Offen lassen, damit man weiterlesen kann.
            var data = new DataPackage();
            data.SetText(preview.Text);
            Clipboard.SetContent(data);
            dialog.PrimaryButtonText = preview.Truncated ? T("Anfang kopiert") : T("Kopiert");
        };
        dialog.SecondaryButtonClick += (_, args) =>
        {
            args.Cancel = true;
            PreviewView.OpenInBrowser(preview.Link);
        };
        return dialog;
    }

    private static StackPanel Body(string text, string language, bool links)
    {
        var panel = new StackPanel { Spacing = 6 };
        if (language is not ("md" or "markdown"))
        {
            Code(panel, text, language);
            return panel;
        }
        foreach (var block in Markdown.Parse(text))
        {
            switch (block.Kind)
            {
                case BlockKind.Code: Code(panel, block.Text, block.Marker); break;
                case BlockKind.Rule: panel.Children.Add(new Border { Height = 1, Background = CodeBack }); break;
                default:
                    var line = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = links };
                    if (block.Kind == BlockKind.Heading) (line.FontSize, line.FontWeight) = (Math.Max(14, 22 - 2 * block.Level), FontWeights.SemiBold);
                    if (block.Kind == BlockKind.Quote) (line.Opacity, line.Margin) = (0.75, new(12, 0, 0, 0));
                    if (block.Kind == BlockKind.Item)
                    {
                        line.Margin = new(8 + 16 * block.Level, 0, 0, 0);
                        line.Inlines.Add(new Run { Text = block.Marker + " " });
                    }
                    foreach (var span in Markdown.Inline(block.Text)) line.Inlines.Add(Inline(span, links));
                    panel.Children.Add(line);
                    break;
            }
        }
        return panel;
    }

    private static Inline Inline(MarkdownSpan span, bool links)
    {
        var run = new Run { Text = span.Style.HasFlag(SpanStyle.Image) ? T("[Bild: {0}]", span.Text) : span.Text };
        if (span.Style.HasFlag(SpanStyle.Bold)) run.FontWeight = FontWeights.Bold;
        if (span.Style.HasFlag(SpanStyle.Italic)) run.FontStyle = Windows.UI.Text.FontStyle.Italic;
        if (span.Style.HasFlag(SpanStyle.Code)) run.FontFamily = Mono;
        // In der Karte gehört der Klick der Karte.
        if (!links || span.Link is not { } address) return run;
        var link = new Hyperlink();
        link.Inlines.Add(run);
        ToolTipService.SetToolTip(link, address.AbsoluteUri);
        link.Click += (_, _) => PreviewView.OpenInBrowser(address);
        return link;
    }

    // In Stücken, weil ein einziger riesiger Textblock sehr langsam wird.
    private static void Code(StackPanel panel, string code, string language)
    {
        var lines = code.Split('\n');
        var parts = new StackPanel { Padding = new(8, 6, 8, 6) };
        foreach (var chunk in lines.Chunk(LinesPerBlock))
        {
            var block = new TextBlock { FontFamily = Mono, FontSize = 13, TextWrapping = TextWrapping.Wrap };
            foreach (var span in CodeColors.Split(string.Join('\n', chunk), language))
            {
                var run = new Run { Text = span.Text };
                var brush = span.Token switch
                {
                    CodeToken.Keyword => Keyword, CodeToken.Text => Literal, CodeToken.Number => Number,
                    CodeToken.Comment or CodeToken.Added => Comment, CodeToken.Removed => Removed, _ => null,
                };
                if (brush is not null) run.Foreground = brush;
                block.Inlines.Add(run);
            }
            parts.Children.Add(block);
        }
        panel.Children.Add(new Border { Child = parts, Background = CodeBack, CornerRadius = new(4) });
    }
}

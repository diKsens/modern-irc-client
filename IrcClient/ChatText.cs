using System.Runtime.CompilerServices;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.UI.Text;

namespace IrcClient;

/// <summary>Stellt eine Chatzeile mit mIRC-Farben und Links in einem TextBlock dar.</summary>
public static class ChatText
{
    // Die 16 klassischen mIRC-Farben.
    private static readonly Color[] Palette =
    [
        Rgb(0xFFFFFF), Rgb(0x000000), Rgb(0x00007F), Rgb(0x009300), Rgb(0xFF0000), Rgb(0x7F0000), Rgb(0x9C009C), Rgb(0xFC7F00),
        Rgb(0xFFFF00), Rgb(0x00FC00), Rgb(0x009393), Rgb(0x00FFFF), Rgb(0x0000FC), Rgb(0xFF00FF), Rgb(0x7F7F7F), Rgb(0xD2D2D2),
    ];

    // Mittlere Helligkeit, damit Nicks auf hellem und dunklem Grund lesbar sind.
    private static readonly int[] NickColors = [0xD94F47, 0xBF6C10, 0x8F7A00, 0x55902A, 0x178F74, 0x1788AD, 0x4480E0, 0x8A70E6, 0xB858D2, 0xD04E96];
    // Ohne Farbtheme je nach Grund, weil ein mittleres Blau auf Dunkel zu schwach ist, erst recht in blasseren Serverzeilen.
    private const int LinkOnLight = 0x1A5FB4, LinkOnDark = 0x6CB6FF, ErrorColor = 0xD9534F;
    private static int? _themeLink;

    // Gemeinsam genutzte Pinsel, damit ein Themewechsel auch schon angezeigte Zeilen umfärbt.
    private static readonly SolidColorBrush[] NickBrushes = [.. NickColors.Select(c => new SolidColorBrush(Rgb(c)))];
    /// <summary>Schrift auf den Avataren, je nach Nickfarbe hell oder dunkel.</summary>
    private static readonly SolidColorBrush[] InkBrushes = [.. NickColors.Select(c => new SolidColorBrush(Ink(c)))];
    private static readonly SolidColorBrush LinkBrush = new(Rgb(LinkOnLight));
    private static readonly SolidColorBrush ErrorBrush = new(Rgb(ErrorColor));

    // Alle Texte, die Schriftart und -größe des Themes tragen. Schwache Verweise, damit nichts am Leben bleibt.
    private static readonly ConditionalWeakTable<TextBlock, object> Fonted = [];
    private static FontFamily? _font;
    private static int _fontSize = ColorTheme.DefaultFontSize;

    /// <summary>Für Texte neben der Nachricht selbst. Der Wert ist der Abstand zur Schriftgröße des Chats.</summary>
    public static readonly DependencyProperty SizeProperty = DependencyProperty.RegisterAttached(
        "Size", typeof(int), typeof(ChatText), new PropertyMetadata(int.MinValue, (d, _) => Track((TextBlock)d)));

    public static int GetSize(DependencyObject target) => (int)target.GetValue(SizeProperty);

    public static void SetSize(DependencyObject target, int value) => target.SetValue(SizeProperty, value);

    private static void Track(TextBlock block)
    {
        Fonted.AddOrUpdate(block, block);
        ApplyFont(block);
    }

    private static void ApplyFont(TextBlock block)
    {
        if (_font is null) block.ClearValue(TextBlock.FontFamilyProperty);
        else block.FontFamily = _font;
        var offset = GetSize(block);
        block.FontSize = _fontSize + (offset == int.MinValue ? 0 : offset);
    }

    public static void UseTheme(ColorTheme? theme)
    {
        var font = theme is { Font.Length: > 0 } ? theme.Font : null;
        var size = theme?.FontSize ?? ColorTheme.DefaultFontSize;
        if (font != _font?.Source || size != _fontSize)
        {
            (_font, _fontSize) = (font is null ? null : new FontFamily(font), size);
            foreach (var (block, _) in Fonted) ApplyFont(block);
        }

        var nicks = theme?.Nicks ?? NickColors;
        for (var i = 0; i < NickBrushes.Length; i++)
        {
            NickBrushes[i].Color = Rgb(nicks[i % nicks.Count]);
            InkBrushes[i].Color = Ink(nicks[i % nicks.Count]);
        }
        _themeLink = theme?.Link;
        ErrorBrush.Color = Rgb(theme is null ? ErrorColor : ColorTheme.Readable(ErrorColor, theme.Background, 4.5));
    }

    /// <summary>Nach <see cref="UseTheme"/> und bei jedem Wechsel zwischen Hell und Dunkel aufrufen.</summary>
    public static void UseBackground(bool isDark) => LinkBrush.Color = Rgb(_themeLink ?? (isDark ? LinkOnDark : LinkOnLight));

    public static readonly DependencyProperty LineProperty = DependencyProperty.RegisterAttached(
        "Line", typeof(ChatLine), typeof(ChatText), new PropertyMetadata(null, OnLineChanged));

    public static ChatLine? GetLine(DependencyObject target) => (ChatLine?)target.GetValue(LineProperty);

    public static void SetLine(DependencyObject target, ChatLine? value) => target.SetValue(LineProperty, value);

    /// <summary>Zeichnet die Zeile neu, wenn sich ihr Text ändert, also bei der Zusammenfassung von Kommen und Gehen.</summary>
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached("Text", typeof(string), typeof(ChatText), new PropertyMetadata("", (d, _) =>
    {
        if (GetLine(d) is { HasDetails: true } line) Render((TextBlock)d, line.Body);
    }));

    public static string GetText(DependencyObject target) => (string)target.GetValue(TextProperty);

    public static void SetText(DependencyObject target, string value) => target.SetValue(TextProperty, value);

    public static readonly DependencyProperty TopicProperty = DependencyProperty.RegisterAttached(
        "Topic", typeof(string), typeof(ChatText), new PropertyMetadata("", (d, e) => Render((TextBlock)d, (string?)e.NewValue ?? "")));

    public static string GetTopic(DependencyObject target) => (string)target.GetValue(TopicProperty);

    public static void SetTopic(DependencyObject target, string value) => target.SetValue(TopicProperty, value);

    public static Brush NickBrush(string nick) => NickBrushes[NickIndex(nick)];

    public static Brush InkBrush(string nick) => InkBrushes[NickIndex(nick)];

    // Weiß wirkt ruhiger und gewinnt deshalb schon bei ausreichendem Kontrast.
    private static Color Ink(int color) => Rgb(ColorTheme.Contrast(0xFFFFFF, color) >= 3 ? 0xFFFFFF : 0x202020);

    private static int NickIndex(string nick)
    {
        var hash = 17u;
        foreach (var c in nick.ToLowerInvariant()) hash = hash * 31 + c;
        return (int)(hash % NickBrushes.Length);
    }

    private static void OnLineChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var block = (TextBlock)d;
        Track(block);
        if (e.NewValue is not ChatLine line)
        {
            block.Inlines.Clear();
            block.TextHighlighters.Clear();
            return;
        }

        // Keine Theme-Ressourcen aus Code: sie folgen dem System und nicht dem in den Einstellungen gewählten Design.
        if (line.Kind == LineKind.Error) block.Foreground = ErrorBrush;
        else block.ClearValue(TextBlock.ForegroundProperty);
        block.Opacity = line.Kind is LineKind.Event or LineKind.Info ? 0.75 : 1;
        block.FontStyle = line.Kind == LineKind.Action ? FontStyle.Italic : FontStyle.Normal;
        Render(block, line.Body);
    }

    private static void Render(TextBlock block, string text)
    {
        block.Inlines.Clear();
        block.TextHighlighters.Clear();
        if (text.Contains('\n')) // Nur die aufgeklappte Zusammenfassung hat mehrere Zeilen, und die enthält keine Formate.
        {
            foreach (var row in text.Split('\n'))
            {
                if (block.Inlines.Count > 0) block.Inlines.Add(new LineBreak());
                block.Inlines.Add(new Run { Text = IrcText.Strip(row) });
            }
            return;
        }
        var position = 0;

        foreach (var segment in IrcText.Parse(text))
        {
            var style = segment.Style;
            var foreground = style.Reverse ? style.Background ?? 0 : style.Foreground;
            var background = style.Reverse ? style.Foreground ?? 1 : style.Background;

            var decorations = TextDecorations.None;
            if (style.Underline) decorations |= TextDecorations.Underline;
            if (style.Strikethrough) decorations |= TextDecorations.Strikethrough;
            var brush = foreground is { } f ? new SolidColorBrush(Palette[f]) : segment.Link is not null ? LinkBrush : null;

            var target = block.Inlines;
            if (segment.Link is { } link)
            {
                var hyperlink = new Hyperlink { NavigateUri = link };
                block.Inlines.Add(hyperlink);
                target = hyperlink.Inlines;
            }
            foreach (var (part, isEmoji) in Emojis.Separate(segment.Text))
            {
                var run = new Run { Text = part };
                if (isEmoji) run.FontFamily = Ui.EmojiFont;
                if (style.Bold) run.FontWeight = FontWeights.Bold;
                if (style.Italic) run.FontStyle = FontStyle.Italic;
                if (decorations != TextDecorations.None) run.TextDecorations = decorations;
                if (brush is not null) run.Foreground = brush;
                target.Add(run);
            }

            if (background is { } b)
            {
                var highlighter = new TextHighlighter { Background = new SolidColorBrush(Palette[b]) };
                if (foreground is { } hf) highlighter.Foreground = new SolidColorBrush(Palette[hf]);
                highlighter.Ranges.Add(new TextRange { StartIndex = position, Length = segment.Text.Length });
                block.TextHighlighters.Add(highlighter);
            }
            position += segment.Text.Length;
        }
    }

    private static Color Rgb(int value) => ThemeManager.ToColor(value);
}

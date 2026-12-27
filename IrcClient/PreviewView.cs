using System.Runtime.CompilerServices;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace IrcClient;

public enum PreviewMode { KnownServices, Always, OnClick, Off }

/// <summary>Zeigt unter einer Chatzeile das Bild, Video oder die Seite hinter dem ersten Link.</summary>
public sealed class PreviewView : UserControl
{
    private const double MaxImageWidth = 400, MaxImageHeight = 260, ThumbnailWidth = 280;

    /// <summary>Die offenen Verbindungen und ob Vorschauen über einen Bouncer laufen sollen.</summary>
    internal static volatile IrcSession[] Sessions = [];
    internal static volatile bool ViaBouncer = true;

    private static readonly LinkPreviewLoader Loader = new(route: () =>
        ViaBouncer && Sessions.FirstOrDefault(s => s.OffersTunnel) is { } bouncer ? bouncer.OpenTunnelAsync : null);
    private static readonly Brush CardBrush = new SolidColorBrush(ColorHelper.FromArgb(0x22, 0x80, 0x80, 0x80));
    private static readonly Brush ShadeBrush = new SolidColorBrush(ColorHelper.FromArgb(0xB0, 0, 0, 0));
    /// <summary>Zeilen, bei denen der Nutzer die Vorschau selbst geladen (true) oder ausgeblendet (false) hat.</summary>
    private static readonly ConditionalWeakTable<ChatLine, object> Choices = [];

    /// <summary>Seiten, bei denen Vorschauen in <see cref="PreviewMode.KnownServices"/> von selbst laden.</summary>
    public static WhitelistFile Whitelist { get; } = new(AppSettings.WhitelistPath);

    internal static VideoRelay Relay(Uri media) => Loader.Relay(media);

    /// <summary>Über denselben Weg wie die Vorschauen im Chat, mit denselben Grenzen.</summary>
    internal static Task<PreviewResult> LoadAsync(Uri link, PreviewWhitelist? whitelist) => Loader.LoadAsync(link, whitelist);

    /// <summary>Ob der Nutzer die Vorschau zu dieser Zeile ausgeblendet hat.</summary>
    internal static bool IsHidden(ChatLine? line) => line is not null && Choices.TryGetValue(line, out var choice) && choice is false;

    /// <summary>Wann Vorschauen laden. Off schaltet sie ganz ab.</summary>
    public static PreviewMode Mode { get; set; }

    public static PreviewChoice Kinds { get; set; }

    /// <summary>Ob Links auf Texte und Code eine Karte bekommen. Unabhängig von <see cref="Kinds"/>.</summary>
    public static bool ShowTexts { get; set; }

    /// <summary>Bild, Video oder Text soll groß gezeigt werden.</summary>
    public static event Action<PreviewView, Preview>? OpenRequested;

    public static readonly DependencyProperty LineProperty = DependencyProperty.Register(
        nameof(Line), typeof(ChatLine), typeof(PreviewView), new PropertyMetadata(null, (d, _) => ((PreviewView)d).Update()));

    public PreviewView() => HorizontalAlignment = HorizontalAlignment.Left;

    public ChatLine? Line
    {
        get => (ChatLine?)GetValue(LineProperty);
        set => SetValue(LineProperty, value);
    }

    private async void Update()
    {
        // Zeilen werden beim Scrollen wiederverwendet, der alte Inhalt darf nie stehen bleiben.
        Content = null!;
        if (Mode == PreviewMode.Off || Line is not { Kind: LineKind.Message or LineKind.OwnMessage or LineKind.Action } line) return;
        if (LinkPreviewLoader.FindLink(line.Body) is not { } link) return;
        if (TextPreview.LooksLikeText(link) ? !ShowTexts : !Kinds.MayLoad(link) && !ShowTexts) return;

        var chosen = Choices.TryGetValue(line, out var value) ? (bool?)value : null;
        if (chosen == false) return;
        // Ein automatischer Abruf würde verraten, welche Links in einem verschlüsselten Chat stehen.
        var automatic = !line.IsEncrypted && (Mode == PreviewMode.Always || (Mode == PreviewMode.KnownServices && Whitelist.Current.MayLoad(link)));
        if (chosen is null && !automatic)
        {
            ShowLoadButton(line, link);
            return;
        }

        var (preview, notListed) = await Loader.LoadAsync(link, chosen is null && Mode == PreviewMode.KnownServices ? Whitelist.Current : null);
        if (Line != line) return;
        if (notListed)
        {
            ShowLoadButton(line, link);
            return;
        }
        if (preview is not null && !(preview.Kind == PreviewKind.Text ? ShowTexts : Kinds.Allows(preview))) return;
        if (preview is not null) Content = Build(preview, line);
        else if (chosen == true) Content = new TextBlock { Text = T("Keine Vorschau verfügbar"), FontSize = 12, Opacity = 0.65 };
    }

    private void ShowLoadButton(ChatLine line, Uri link)
    {
        var button = new Button { Content = T("Vorschau laden"), FontSize = 12, Padding = new(8, 2, 8, 3), Margin = new(0, 2, 0, 2) };
        ToolTipService.SetToolTip(button, T("Der Server hinter dem Link erfährt dabei deine IP-Adresse."));
        button.Click += (_, _) => Choose(line, true);
        if (Mode == PreviewMode.KnownServices && !line.IsEncrypted && PreviewWhitelist.TryParseHost(link.AbsoluteUri, out var host) && !Whitelist.Current.MayLoad(link) && link is { Scheme: "https", IsDefaultPort: true })
        {
            var menu = new MenuFlyout();
            Ui.AddItem(menu, T("{0} auf die Whitelist setzen", host), () => AddToWhitelist(line, host));
            button.ContextFlyout = menu;
        }
        Content = button;
    }

    private void AddToWhitelist(ChatLine line, string host)
    {
        var list = Whitelist.Current;
        try { Whitelist.Save(list, list.Merge(new(new Dictionary<string, PreviewChoice> { [host] = PreviewChoice.All }))); }
        catch (IOException ex)
        {
            Content = new TextBlock { Text = T("Die Whitelist lässt sich nicht speichern: {0}", ex.Message), FontSize = 12, Opacity = 0.65, TextWrapping = TextWrapping.Wrap };
            return;
        }
        if (Line == line) Update();
    }

    private void Choose(ChatLine line, bool show)
    {
        Choices.AddOrUpdate(line, show);
        if (Line == line) Update();
    }

    private UIElement Build(Preview preview, ChatLine line)
    {
        FrameworkElement content = preview.Kind switch
        {
            PreviewKind.Image => Picture(preview, MaxImageWidth, MaxImageHeight),
            PreviewKind.Video => VideoCard(preview),
            PreviewKind.Text => TextViews.Card(preview),
            _ => PageCard(preview),
        };
        // Kein Button als Hülle: dessen Hover-Effekt würde das Bild überdecken.
        var card = new Border { Child = content, CornerRadius = new(6), Background = CardBrush, Margin = new(0, 4, 0, 6), HorizontalAlignment = HorizontalAlignment.Left };
        card.Tapped += (_, e) =>
        {
            e.Handled = true;
            if (preview.Kind == PreviewKind.Page) OpenInBrowser(preview.Link);
            else OpenRequested?.Invoke(this, preview);
        };
        var menu = new MenuFlyout();
        Item(T("Im Browser öffnen"), () => OpenInBrowser(preview.Link));
        Item(T("Vorschau ausblenden"), () => Choose(line, false));
        card.ContextFlyout = menu;
        return card;

        void Item(string text, Action action)
        {
            var item = new MenuFlyoutItem { Text = text };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
    }

    private static FrameworkElement PageCard(Preview preview)
    {
        var panel = new StackPanel { Padding = new(12, 8, 12, 10), Spacing = 3, MaxWidth = 440 };
        panel.Children.Add(new TextBlock { Text = preview.Site, FontSize = 12, Opacity = 0.65 });
        panel.Children.Add(new TextBlock { Text = preview.Title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis });
        if (preview.Description.Length > 0)
            panel.Children.Add(new TextBlock { Text = preview.Description, FontSize = 13, Opacity = 0.8, TextWrapping = TextWrapping.Wrap, MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis });
        if (preview.Image is null) return panel;

        var picture = Picture(preview, ThumbnailWidth, 170);
        picture.Margin = new(0, 5, 0, 0);
        picture.HorizontalAlignment = HorizontalAlignment.Left;
        if (preview.Site == "YouTube")
        {
            var stack = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
            stack.Children.Add(picture);
            stack.Children.Add(PlayBadge());
            panel.Children.Add(stack);
        }
        else panel.Children.Add(picture);
        return panel;
    }

    private static FrameworkElement VideoCard(Preview preview)
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = preview.Title.Length > 0 ? preview.Title : T("Video"), FontWeight = FontWeights.SemiBold, MaxWidth = 300, TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock { Text = string.Join(" · ", new[] { preview.Site, preview.Description }.Where(t => t.Length > 0)), FontSize = 12, Opacity = 0.65 });
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Padding = new(12, 10, 16, 10) };
        row.Children.Add(PlayBadge());
        row.Children.Add(text);
        return row;
    }

    internal static FrameworkElement PlayBadge() => new Border
    {
        Width = 44, Height = 44, CornerRadius = new(22), Background = ShadeBrush,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        Child = new SymbolIcon(Symbol.Play) { Foreground = new SolidColorBrush(Colors.White) },
    };

    private static FrameworkElement Picture(Preview preview, double maxWidth, double maxHeight)
    {
        // Größe sofort festlegen, damit die Zeile beim Entpacken nicht springt.
        var scale = Math.Min(1, Math.Min(maxWidth / preview.Width, maxHeight / preview.Height));
        var image = new Image { Width = Math.Max(1, preview.Width * scale), Height = Math.Max(1, preview.Height * scale), Stretch = Stretch.Uniform };
        SetSource(image, preview.Image!, (int)Math.Ceiling(image.Width * 2));
        return new Border { Child = image, CornerRadius = new(6), Width = image.Width, Height = image.Height };
    }

    public static async void SetSource(Image image, byte[] data, int decodeWidth = 0)
    {
        try
        {
            var bitmap = new BitmapImage();
            if (decodeWidth > 0) bitmap.DecodePixelWidth = decodeWidth;
            using var stream = new MemoryStream(data);
            await bitmap.SetSourceAsync(stream.AsRandomAccessStream());
            image.Source = bitmap;
        }
        catch (Exception) { } // Beschädigtes Bild: Fehlertyp hängt vom Decoder ab, die Fläche bleibt leer.
    }

    public static async void OpenInBrowser(Uri link)
    {
        if (link.Scheme is "http" or "https") await Windows.System.Launcher.LaunchUriAsync(link);
    }
}

using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;

namespace IrcClient;

/// <summary>Ein Bild oder Video in der Medienübersicht.</summary>
public sealed class MediaTile : UserControl
{
    public const double TileWidth = 180, TileHeight = 172;
    private const double PictureHeight = 130;

    public static readonly DependencyProperty EntryProperty = DependencyProperty.Register(
        nameof(Entry), typeof(object), typeof(MediaTile), new PropertyMetadata(null, (d, _) => ((MediaTile)d).Update()));

    public object? Entry
    {
        get => GetValue(EntryProperty);
        set => SetValue(EntryProperty, value);
    }

    private readonly Border _picture = new() { Height = PictureHeight, CornerRadius = new(6), Background = new SolidColorBrush(ColorHelper.FromArgb(0x22, 0x80, 0x80, 0x80)) };
    private readonly TextBlock _caption = new() { FontSize = 12, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private Preview? _preview;

    public MediaTile()
    {
        Width = TileWidth;
        var footer = new Grid { ColumnSpacing = 4 };
        footer.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var jump = JumpButton(this, () => Entry as MediaItem);
        Grid.SetColumn(jump, 1);
        footer.Children.Add(_caption);
        footer.Children.Add(jump);
        Content = new StackPanel { Spacing = 2, Children = { _picture, footer } };
        _picture.Tapped += (_, e) =>
        {
            e.Handled = true;
            if (Entry is not MediaItem item || _preview is null) return;
            if (_preview.Kind == PreviewKind.Page) PreviewView.OpenInBrowser(item.Link);
            else GalleryView.Of(this)?.ShowMedia(_preview);
        };
    }

    private async void Update()
    {
        // Kacheln werden beim Scrollen wiederverwendet.
        _preview = null;
        _picture.Child = null;
        if (Entry is not MediaItem item) return;

        _caption.Text = Caption(item);
        ToolTipService.SetToolTip(this, item.Link.AbsoluteUri);
        ContextFlyout = Menu(this, item);

        // Von selbst lädt hier nur, was auf der Whitelist steht: die Übersicht ruft viele alte Links auf einmal ab.
        var list = PreviewView.Whitelist.Current;
        if (PreviewView.Mode == PreviewMode.OnClick || PreviewView.IsHidden(item.Source.Line) || !list.MayLoad(item.Link)) ShowLoadButton(item);
        else await LoadAsync(item, list);
    }

    private void ShowLoadButton(MediaItem item)
    {
        var button = new Button { Content = T("Vorschau laden"), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        ToolTipService.SetToolTip(button, T("Der Server hinter dem Link erfährt dabei deine IP-Adresse."));
        button.Click += async (_, _) => await LoadAsync(item, null);
        _picture.Child = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 8, Padding = new(8), Children = { FileLabel(item), button } };
    }

    private async Task LoadAsync(MediaItem item, PreviewWhitelist? list)
    {
        _picture.Child = FileLabel(item);
        var (preview, notListed) = await PreviewView.LoadAsync(item.Link, list);
        if (!ReferenceEquals(Entry, item)) return;
        if (notListed) ShowLoadButton(item);
        if (preview is null || !PreviewView.Kinds.Allows(preview))
        {
            if (!notListed) _picture.Child = FileLabel(item, T("Keine Vorschau verfügbar"));
            return;
        }
        _preview = preview;

        if (preview.Image is { } data)
        {
            var content = new Grid();
            var image = new Image { Stretch = Stretch.Uniform };
            PreviewView.SetSource(image, data, (int)TileWidth * 2);
            content.Children.Add(image);
            if (item.Kind == MediaKind.Video) content.Children.Add(PreviewView.PlayBadge());
            _picture.Child = content;
        }
        else if (item.Kind == MediaKind.Video)
            _picture.Child = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { PreviewView.PlayBadge(), FileLabel(item) } };
        else _picture.Child = FileLabel(item);
    }

    private static TextBlock FileLabel(MediaItem item, string? note = null)
    {
        var file = Uri.UnescapeDataString(item.Link.Segments[^1].Trim('/'));
        var name = LinkPreviewLoader.IsYouTube(item.Link) || file.Length == 0 ? item.Link.Host : file;
        return new()
        {
            Text = note is null ? name : $"{name}\n{note}", FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new(8),
            TextWrapping = TextWrapping.Wrap, MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
        };
    }

    internal static string Caption(MediaItem item)
    {
        var time = item.Source.Time;
        return $"{item.Nick} · {(time.Date == DateTime.Today ? time.ToString("HH:mm") : time.ToString(T("dd.MM.yyyy HH:mm")))}";
    }

    internal static Button JumpButton(FrameworkElement owner, Func<MediaItem?> item)
    {
        var button = new Button { Content = new FontIcon { Glyph = "\uE8BD", FontSize = 14 }, Style = (Style)Application.Current.Resources["IconButton"] };
        ToolTipService.SetToolTip(button, T("Zur Nachricht springen"));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, T("Zur Nachricht springen"));
        button.Click += (_, _) =>
        {
            if (item() is { } entry) GalleryView.Of(owner)?.Jump(entry.Source);
        };
        return button;
    }

    internal static MenuFlyout Menu(FrameworkElement owner, MediaItem item)
    {
        var menu = new MenuFlyout();
        Ui.AddItem(menu, T("Zur Nachricht springen"), () => GalleryView.Of(owner)?.Jump(item.Source));
        Ui.AddItem(menu, T("Im Browser öffnen"), () => PreviewView.OpenInBrowser(item.Link));
        Ui.AddItem(menu, T("Link kopieren"), () =>
        {
            var data = new DataPackage();
            data.SetText(item.Link.AbsoluteUri);
            Clipboard.SetContent(data);
        });
        return menu;
    }
}

/// <summary>Ein Eintrag in der Liste der Medienübersicht. Ruft nichts ab.</summary>
public sealed class MediaRow : UserControl
{
    public static readonly DependencyProperty EntryProperty = DependencyProperty.Register(
        nameof(Entry), typeof(object), typeof(MediaRow), new PropertyMetadata(null, (d, _) => ((MediaRow)d).Update()));

    public object? Entry
    {
        get => GetValue(EntryProperty);
        set => SetValue(EntryProperty, value);
    }

    private readonly TextBlock _link = new() { TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _caption = new() { FontSize = 12, Opacity = 0.7, TextTrimming = TextTrimming.CharacterEllipsis };

    public MediaRow()
    {
        var open = new Button
        {
            Content = new StackPanel { Children = { _link, _caption } },
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new(10, 5, 10, 6),
        };
        open.Click += (_, _) =>
        {
            if (Entry is MediaItem item) PreviewView.OpenInBrowser(item.Link);
        };
        var jump = MediaTile.JumpButton(this, () => Entry as MediaItem);
        Grid.SetColumn(jump, 1);
        var row = new Grid { ColumnSpacing = 6 };
        row.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        row.Children.Add(open);
        row.Children.Add(jump);
        Content = row;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
    }

    private void Update()
    {
        if (Entry is not MediaItem item) return;
        _link.Text = item.Link.AbsoluteUri;
        _caption.Text = MediaTile.Caption(item);
        ToolTipService.SetToolTip(this, item.Link.AbsoluteUri);
        ContextFlyout = MediaTile.Menu(this, item);
    }
}

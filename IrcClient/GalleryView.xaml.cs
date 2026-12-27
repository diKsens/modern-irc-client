using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace IrcClient;

/// <summary>Alle Bilder, Videos, Links und Dateien eines Channels.</summary>
public sealed partial class GalleryView : UserControl
{
    private const int MaxItems = 2000;

    private readonly List<(ToggleButton Button, MediaKind Kind, string Name)> _tabs = [];
    private List<MediaItem> _items = [];
    private CancellationTokenSource? _load;

    public GalleryView()
    {
        InitializeComponent();
        DialogSize.Follow(this, Panel);
        foreach (var (kind, name) in new[] { (MediaKind.Image, T("Bilder")), (MediaKind.Video, T("Videos")), (MediaKind.Link, T("Links")), (MediaKind.File, T("Dateien")) })
        {
            var button = new ToggleButton();
            button.Click += (_, _) => Select(kind);
            _tabs.Add((button, kind, name));
            Tabs.Children.Add(button);
        }
        KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Escape) return;
            e.Handled = true;
            Close();
        };
    }

    public event Action? Closed;

    /// <summary>Ein geladenes Bild oder Video soll groß gezeigt werden.</summary>
    public Action<Preview> ShowMedia { get; set; } = _ => { };

    /// <summary>Zeigt die Nachricht, aus der ein Eintrag stammt.</summary>
    public Action<HistoryHit> Jump { get; set; } = _ => { };

    public bool IsOpen => Visibility == Visibility.Visible;

    public void FocusView() => CloseButton.Focus(FocusState.Programmatic);

    public async void Open(Conversation conversation, bool logging)
    {
        _load?.Cancel();
        var cancel = _load = new CancellationTokenSource();
        _items = [];
        TitleText.Text = T("Medien in {0}", conversation.Name);
        Items.ItemsSource = null;
        Fill();
        HintText.Text = T("Lade …");
        HintText.Visibility = Visibility.Visible;
        Visibility = Visibility.Visible;
        FocusView();

        var (network, window, lines) = (conversation.Session.Status.Name, conversation.Name, conversation.Lines.ToArray());
        try
        {
            var items = await Task.Run(() => MediaGallery.CollectAsync(AppSettings.LogFolder, conversation, network, window, lines, MaxItems, cancel.Token), cancel.Token);
            if (cancel.IsCancellationRequested) return;
            _items = items;
        }
        catch (OperationCanceledException) { return; }

        // Mit der ersten Art beginnen, zu der es etwas gibt.
        Select(_tabs.Select(t => t.Kind).FirstOrDefault(k => _items.Any(i => i.Kind == k)));
        if (!logging) Hint(T("Das Mitschreiben ist aus, deshalb siehst du nur Links aus dieser Sitzung."));
    }

    public void Close()
    {
        if (!IsOpen) return;
        _load?.Cancel();
        Visibility = Visibility.Collapsed;
        Items.ItemsSource = null; // Laufende Vorschauen sollen nichts mehr aufbauen.
        _items = [];
        Closed?.Invoke();
    }

    private void Fill()
    {
        foreach (var (button, kind, name) in _tabs) button.Content = $"{name} ({_items.Count(i => i.Kind == kind)})";
    }

    private void Select(MediaKind kind)
    {
        foreach (var (button, other, _) in _tabs) button.IsChecked = other == kind;
        Fill();
        var shown = _items.Where(i => i.Kind == kind).ToList();

        // Kacheln nur, wenn der Nutzer für diese Art Vorschauen möchte, sonst eine schlichte Liste.
        var tiles = PreviewView.Mode != PreviewMode.Off && kind switch
        {
            MediaKind.Image => PreviewView.Kinds.Images,
            MediaKind.Video => PreviewView.Kinds.Videos,
            _ => false,
        };
        Items.ItemsSource = null;
        Items.ItemTemplate = (DataTemplate)Resources[tiles ? "Tile" : "Row"];
        Items.Layout = tiles
            ? new UniformGridLayout { MinItemWidth = MediaTile.TileWidth, MinItemHeight = MediaTile.TileHeight, MinRowSpacing = 8, MinColumnSpacing = 8 }
            : new StackLayout { Spacing = 4 };
        Items.ItemsSource = shown;
        Scroller.ChangeView(null, 0, null, true);
        Hint(shown.Count == 0 ? T("Nichts gefunden.") : _items.Count >= MaxItems ? T("Nur die neuesten {0} Links.", MaxItems) : "");
    }

    private void Hint(string text)
    {
        HintText.Text = text;
        HintText.Visibility = Ui.ShowText(text);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void OnShadeTapped(object sender, TappedRoutedEventArgs e)
    {
        if (e.OriginalSource == Shade) Close();
    }

    /// <summary>Die Übersicht, zu der ein Eintrag gehört.</summary>
    internal static GalleryView? Of(DependencyObject? element)
    {
        while (element is not null and not GalleryView) element = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(element);
        return element as GalleryView;
    }
}

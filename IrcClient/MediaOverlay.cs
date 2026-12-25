using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Xaml.Media;
using Windows.Media.Core;
using Windows.System;

namespace IrcClient;

/// <summary>Zeigt ein Bild oder Video groß über dem Chat. Klick daneben oder Esc schließt.</summary>
public sealed class MediaOverlay : UserControl
{
    private readonly Grid _stage = new();
    private readonly TextBlock _title = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = new SolidColorBrush(Colors.White) };
    private readonly Button _close = new() { Content = T("Schließen") };
    private MediaPlayerElement? _player;
    private VideoRelay? _relay;
    private Preview? _preview;

    public MediaOverlay()
    {
        Visibility = Visibility.Collapsed;
        RequestedTheme = ElementTheme.Dark;
        var browser = new Button { Content = T("Im Browser öffnen") };
        browser.Click += (_, _) =>
        {
            if (_preview is { } preview) PreviewView.OpenInBrowser(preview.Link);
            Close();
        };
        _close.Click += (_, _) => Close();

        var bar = new Grid { ColumnSpacing = 8, Padding = new(16, 10, 16, 10) };
        bar.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        Grid.SetColumn(browser, 1);
        Grid.SetColumn(_close, 2);
        bar.Children.Add(_title);
        bar.Children.Add(browser);
        bar.Children.Add(_close);

        var root = new Grid { Background = new SolidColorBrush(ColorHelper.FromArgb(0xE6, 0, 0, 0)) };
        root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        root.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        Grid.SetRow(_stage, 1);
        _stage.Margin = new(24, 0, 24, 24);
        root.Children.Add(bar);
        root.Children.Add(_stage);
        root.Tapped += (_, e) => { if (e.OriginalSource == root || e.OriginalSource == _stage) Close(); };
        KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Escape) return;
            e.Handled = true;
            Close();
        };
        Content = root;
    }

    public event Action? Closed;

    public void Open(Preview preview)
    {
        Clear();
        _preview = preview;
        _title.Text = preview.Title.Length > 0 ? preview.Title : preview.Site;
        Visibility = Visibility.Visible;
        if (preview is { Kind: PreviewKind.Video, Media: { } media }) Play(media);
        else if (preview.Image is { } data)
        {
            var image = new Image { Stretch = Stretch.Uniform, MaxWidth = preview.Width, MaxHeight = preview.Height };
            PreviewView.SetSource(image, data);
            _stage.Children.Add(image);
        }
        _close.Focus(FocusState.Programmatic);
    }

    private void Play(Uri media)
    {
        if (OperatingSystem.IsLinux() && !HasVlc())
        {
            ShowMessage(T("Für Videos braucht der Client unter Linux VLC (Paket „vlc“). Du kannst das Video auch im Browser öffnen."));
            return;
        }
        try
        {
            var player = new MediaPlayerElement { AreTransportControlsEnabled = true, AutoPlay = true, Stretch = Stretch.Uniform };
            _player = player;
            _stage.Children.Add(player);
            player.Source = MediaSource.CreateFromUri((_relay = PreviewView.Relay(media)).Address);
            if (player.MediaPlayer is { } core)
                core.MediaFailed += (_, _) => DispatcherQueue.TryEnqueue(() =>
                {
                    if (_player != player) return;
                    Clear();
                    ShowMessage(T("Das Video lässt sich hier nicht abspielen. Versuch es im Browser."));
                });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) // Fehlertyp hängt von der Videobibliothek ab.
        {
            Clear();
            ShowMessage(T("Das Video lässt sich hier nicht abspielen ({0}). Versuch es im Browser.", ex.Message));
        }
    }

    private static bool HasVlc()
    {
        if (!NativeLibrary.TryLoad("libvlc.so.5", out var handle)) return false;
        NativeLibrary.Free(handle);
        return true;
    }

    private void ShowMessage(string text) => _stage.Children.Add(new TextBlock
    {
        Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 420, Foreground = new SolidColorBrush(Colors.White),
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    });

    public void Close()
    {
        if (Visibility == Visibility.Collapsed) return;
        Clear();
        _preview = null;
        Visibility = Visibility.Collapsed;
        Closed?.Invoke();
    }

    private void Clear()
    {
        if (_player is { } player)
        {
            _player = null;
            player.MediaPlayer?.Pause(); // Sonst läuft der Ton weiter.
            player.Source = null;
        }
        _relay?.Dispose();
        _relay = null;
        _stage.Children.Clear();
    }
}

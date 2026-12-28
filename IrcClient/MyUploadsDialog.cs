namespace IrcClient;

/// <summary>Was man selbst hochgeladen hat: die auf diesem Rechner gemerkte Liste und, bei Zipline, alles auf dem Server.</summary>
public sealed class MyUploadsDialog : ContentDialog
{
    private const int ShownLocal = 50;
    private static readonly Uploader Uploader = new();

    private readonly UploadServers _servers;
    private readonly List<UploadServer> _remote;
    private readonly ComboBox _source = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly StackPanel _rows = new() { Spacing = 4 };
    private readonly Button _more = new() { Content = T("Mehr laden"), Visibility = Visibility.Collapsed };
    private readonly TextBlock _hint = new() { FontSize = 12, Opacity = 0.75, TextWrapping = TextWrapping.Wrap };
    private CancellationTokenSource _cancel = new();
    private int _page;

    public MyUploadsDialog(UploadServers servers)
    {
        _servers = servers;
        _remote = [.. servers.Load().Select(s => s.Server).Where(Uploader.CanList).DistinctBy(Uploader.ListKey)];
        Title = T("Meine Uploads");
        CloseButtonText = T("Schließen");

        _source.ItemsSource = new[] { T("Von diesem Rechner aus hochgeladen") }.Concat(_remote.Select(s => T("Alles auf {0} ({1})", s.Name, s.Host))).ToList();
        _source.SelectionChanged += (_, _) => Reload();
        _more.Click += async (_, _) => await LoadPageAsync();
        Closed += (_, _) => _cancel.Cancel();
        Content = new ScrollViewer
        {
            Content = new StackPanel { Spacing = 12, Padding = new(0, 0, 12, 0), MaxWidth = 760, Children = { _source, Sections.Card("", _hint, _rows, _more) } },
        };
        _source.SelectedIndex = 0;
    }

    private UploadServer? Server => _source.SelectedIndex > 0 ? _remote[_source.SelectedIndex - 1] : null;

    private async void Reload()
    {
        _cancel.Cancel();
        _cancel = new();
        _rows.Children.Clear();
        _more.Visibility = Visibility.Collapsed;
        _page = 0;
        if (Server is null) ShowLocal();
        else await LoadPageAsync();
    }

    private void ShowLocal()
    {
        _rows.Children.Clear();
        var uploads = _servers.History();
        _hint.Text = uploads.Count == 0 ? T("Noch nichts hochgeladen.") : T("Löschen geht hier nur, wenn der Server beim Hochladen einen Link dafür geliefert hat.");
        foreach (var upload in uploads.Take(ShownLocal))
        {
            var buttons = new List<Button> { Icon("\uE8A7", T("Im Browser öffnen"), () => Open(upload.Link)) };
            if (upload.DeleteLink is { } delete) buttons.Add(Icon("\uE74D", T("Auf dem Server löschen (öffnet den Browser)"), () => Open(delete)));
            buttons.Add(Icon("\uE711", T("Nur aus dieser Liste entfernen"), () =>
            {
                _servers.Forget(upload);
                ShowLocal();
            }));
            _rows.Children.Add(Row($"{upload.Time:dd.MM.yyyy HH:mm}  {upload.Link}", $"{upload.Link}\n{upload.Server}", buttons));
        }
    }

    private async Task LoadPageAsync()
    {
        if (Server is not { } server) return;
        var ct = _cancel.Token;
        _more.IsEnabled = false;
        _hint.Text = T("Lade …");
        try
        {
            var result = await Uploader.ListAsync(server, _page + 1, ct);
            if (ct.IsCancellationRequested) return;
            _page++;
            foreach (var file in result.Files) _rows.Children.Add(FileRow(server, file));
            _more.Visibility = Ui.Show(result.HasMore);
            _hint.Text = _rows.Children.Count == 0 ? T("Auf dem Server liegt nichts.") : T("Löschen ist endgültig.");
        }
        catch (IOException ex) { if (!ct.IsCancellationRequested) _hint.Text = ex.Message; }
        catch (OperationCanceledException) { }
        finally { _more.IsEnabled = true; }
    }

    private Grid FileRow(UploadServer server, RemoteFile file)
    {
        var buttons = new List<Button>();
        if (file.Link is { } link) buttons.Add(Icon("\uE8A7", T("Im Browser öffnen"), () => Open(link)));
        Grid row = null!;
        // Ein zweiter Dialog geht nicht, deshalb fragt der Knopf selbst nach.
        var delete = new Button { Content = T("Löschen"), FontSize = 12 };
        var confirmed = false;
        delete.Click += async (_, _) =>
        {
            if (!confirmed)
            {
                confirmed = true;
                delete.Content = T("Wirklich löschen?");
                return;
            }
            delete.IsEnabled = false;
            try
            {
                await Uploader.DeleteAsync(server, file, CancellationToken.None);
                _rows.Children.Remove(row);
                if (_servers.History().FirstOrDefault(u => u.Link == file.Link) is { } known) _servers.Forget(known);
                _hint.Text = T("{0} ist gelöscht.", file.Name);
            }
            catch (IOException ex)
            {
                _hint.Text = ex.Message;
                _hint.StartBringIntoView();
                delete.IsEnabled = true;
            }
        };
        delete.LostFocus += (_, _) => (confirmed, delete.Content) = (false, T("Löschen"));
        buttons.Add(delete);
        var text = $"{file.Created:dd.MM.yyyy HH:mm}  {file.Name}  ({Ui.Size(file.Size)})";
        return row = Row(text.Trim(), file.Link ?? file.Name, buttons);
    }

    private static Grid Row(string text, string tip, List<Button> buttons)
    {
        var label = new TextBlock { Text = text, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        ToolTipService.SetToolTip(label, tip);
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        foreach (var button in buttons) panel.Children.Add(button);
        var row = new Grid { ColumnSpacing = 6, ColumnDefinitions = { new() { Width = new(1, GridUnitType.Star) }, new() { Width = GridLength.Auto } }, Children = { label, panel } };
        Grid.SetColumn(panel, 1);
        return row;
    }

    private static void Open(string link)
    {
        if (Uri.TryCreate(link, UriKind.Absolute, out var address)) PreviewView.OpenInBrowser(address);
    }

    private static Button Icon(string glyph, string tip, Action action)
    {
        var button = new Button { Content = new FontIcon { Glyph = glyph, FontSize = 12 }, Style = (Style)Application.Current.Resources["IconButton"] };
        ToolTipService.SetToolTip(button, tip);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, tip);
        button.Click += (_, _) => action();
        return button;
    }
}

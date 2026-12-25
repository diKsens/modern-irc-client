namespace IrcClient;

/// <summary>Richtet Upload-Server aus .sxcu-Dateien ein.</summary>
public sealed class UploadServersDialog : ContentDialog
{
    private readonly UploadServers _servers;
    private readonly AppSettings _settings;
    private readonly ComboBox _images = Choice(T("Bilder hochladen zu"));
    private readonly ComboBox _texts = Choice(T("Texte hochladen zu"));
    private readonly ComboBox _installed = Choice(T("Eingerichtete Server"));
    private readonly Button _remove = new() { Content = T("Entfernen"), VerticalAlignment = VerticalAlignment.Bottom };
    private readonly TextBox _path = new() { Header = T("Server hinzufügen"), PlaceholderText = T("Pfad zur .sxcu-Datei") };
    private readonly TextBlock _hint = Hint("");
    private IReadOnlyList<(string Id, UploadServer Server)> _all = [];
    private bool _loading;

    public UploadServersDialog(UploadServers servers, AppSettings settings)
    {
        _servers = servers;
        _settings = settings;
        Title = "Upload-Server";
        CloseButtonText = T("Schließen");

        _images.SelectionChanged += (_, _) => Select(_images);
        _texts.SelectionChanged += (_, _) => Select(_texts);
        _remove.Click += OnRemove;
        var browse = new Button { Content = T("Durchsuchen") };
        browse.Click += OnBrowse;
        var add = new Button { Content = T("Hinzufügen") };
        add.Click += (_, _) => Add();
        var dpaste = new Button { Content = T("dpaste.com für Texte") };
        ToolTipService.SetToolTip(dpaste, T("Öffentlicher Dienst ohne Konto, Texte verfallen nach 30 Tagen"));
        dpaste.Click += (_, _) => AddDpaste();

        var installed = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new() { Width = new(1, GridUnitType.Star) }, new() { Width = GridLength.Auto } }, Children = { _installed, _remove } };
        Grid.SetColumn(_remove, 1);
        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Spacing = 10, Width = 440, Padding = new(0, 0, 12, 0),
                Children =
                {
                    _images, _texts, _path,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { browse, add, dpaste } },
                    _hint,
                    Hint(T("Zipline, XBackBone und viele andere Server erzeugen eine .sxcu-Datei für das Programm ShareX. Sie enthält oft einen Schlüssel, nimm also nur eigene.")),
                    installed,
                },
            },
        };
        Load();
    }

    private void Load()
    {
        _loading = true;
        _all = _servers.Load();
        Fill(_images, _all.Where(s => s.Server.TakesImages), _settings.ImageServer, T("Noch kein Server für Bilder"));
        Fill(_texts, _all.Where(s => s.Server.TakesText), _settings.TextServer, T("Noch kein Server für Texte"));
        Fill(_installed, _all, "", T("Keine"));
        _remove.IsEnabled = _all.Count > 0;
        _loading = false;

        static void Fill(ComboBox box, IEnumerable<(string Id, UploadServer Server)> servers, string chosen, string empty)
        {
            box.Items.Clear();
            foreach (var (id, server) in servers)
                box.Items.Add(new ComboBoxItem { Tag = id, Content = server.Name == server.Host ? server.Host : $"{server.Name} ({server.Host})" });
            box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == chosen) ?? box.Items.FirstOrDefault();
            box.PlaceholderText = empty;
            box.IsEnabled = box.Items.Count > 0;
        }
    }

    private void Select(ComboBox box)
    {
        if (_loading || box.SelectedItem is not ComboBoxItem { Tag: string id }) return;
        if (box == _images) _settings.ImageServer = id;
        else _settings.TextServer = id;
        _settings.Save();
        _hint.Text = Warning(_all.First(s => s.Id == id).Server);
    }

    private static string Warning(UploadServer server) =>
        server.IsEncrypted ? "" : T("Achtung: Die Verbindung zu {0} ist nicht verschlüsselt. Inhalte und Schlüssel kann unterwegs jeder mitlesen.", server.Host);

    private async void OnBrowse(object sender, RoutedEventArgs e)
    {
        try
        {
            if (await Ui.PickFileAsync(UploadServer.Extension) is not { } path) return;
            _path.Text = path;
            Add();
        }
        catch (Exception ex) // Je nach Linux-Desktop fehlt der Dateidialog, und der Fehlertyp ist nicht festgelegt.
        {
            _hint.Text = T("Der Dateidialog lässt sich nicht öffnen ({0}). Trag den Pfad von Hand ein.", ex.Message);
        }
    }

    private void Add()
    {
        try
        {
            Added(_servers.Add(_path.Text.Trim().Trim('"')));
            _path.Text = "";
        }
        catch (Exception ex) when (ex is FormatException or IOException) { _hint.Text = ex.Message; }
    }

    private void AddDpaste()
    {
        try { Added(_servers.AddDpaste()); }
        catch (IOException ex) { _hint.Text = ex.Message; }
    }

    private void Added(string id)
    {
        var server = _servers.Load().First(s => s.Id == id).Server;
        if (server.TakesImages) _settings.ImageServer = id;
        if (server.TakesText) _settings.TextServer = id;
        _settings.Save();
        Load();
        var what = server is { TakesImages: true, TakesText: true } ? T("Bilder und Texte") : server.TakesImages ? T("Bilder") : T("Texte");
        _hint.Text = T("Eingerichtet. {0} gehen jetzt an {1}. {2}", what, server.Host, Warning(server));
    }

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        if (_installed.SelectedItem is not ComboBoxItem { Tag: string id, Content: string name }) return;
        try { _servers.Remove(id); }
        catch (IOException ex)
        {
            _hint.Text = ex.Message;
            return;
        }
        Load();
        _hint.Text = T("{0} ist entfernt. Bereits Hochgeladenes bleibt auf dem Server.", name);
    }

    private static ComboBox Choice(string header) => new() { Header = header, HorizontalAlignment = HorizontalAlignment.Stretch };

    private static TextBlock Hint(string text) => new() { Text = text, FontSize = 12, Opacity = 0.75, TextWrapping = TextWrapping.Wrap };
}

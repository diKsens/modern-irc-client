namespace IrcClient;

/// <summary>Sichert Einstellungen, Themes und Skripte in eine Datei oder liest sie ein.</summary>
public sealed class BackupDialog : ContentDialog
{
    private readonly TextBox _target = new() { Header = T("Sichern nach") };
    private readonly TextBox _source = new() { Header = T("Einlesen aus"), PlaceholderText = T("Pfad zur ZIP-Datei") };
    private readonly TextBlock _saved = Hint(T("Enthält Netze, Einstellungen, Themes, Skripte, Notizen, Lesezeichen und die Whitelist der Vorschau. Passwörter, Logs und der Schlüssel für verschlüsselte Chats sind nicht dabei."));
    private readonly TextBlock _found = Hint(T("Themes und Skripte mit gleichem Namen werden ersetzt. Dein jetziger Stand wird vorher gesichert."));
    private readonly Button _apply = new() { Content = T("Übernehmen und beenden"), Visibility = Visibility.Collapsed };
    private string _inspected = "";

    public BackupDialog()
    {
        Title = T("Sicherung");
        CloseButtonText = T("Schließen");
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (documents.Length == 0) documents = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        _target.Text = Path.Combine(documents, $"modern-irc-client-{DateTime.Now:yyyy-MM-dd}.zip");
        _source.TextChanged += (_, _) => _apply.Visibility = Visibility.Collapsed;

        var save = Sections.Button("\uE74E", T("Sichern"));
        save.Click += OnSave;
        var browse = Sections.Button("\uE8B7", T("Durchsuchen"));
        browse.Click += OnBrowse;
        var inspect = Sections.Button("\uE721", T("Prüfen"));
        inspect.Click += (_, _) => Inspect();
        _apply.Click += OnApply;

        Content = new StackPanel
        {
            Spacing = 12, MaxWidth = 760,
            Children =
            {
                Sections.Card(T("Sichern"), _target, save, _saved),
                Sections.Card(T("Einlesen"), _source, Sections.Buttons(browse, inspect, _apply), new ScrollViewer { Content = _found, MaxHeight = 220 }),
            },
        };
    }

    /// <summary>Eine Sicherung ist vorgemerkt, der Client soll sich beenden.</summary>
    public bool WantsExit { get; private set; }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        var target = _target.Text.Trim();
        if (!Path.IsPathFullyQualified(target))
        {
            _saved.Text = T("Gib den vollen Pfad an.");
            return;
        }
        if (!target.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) target += ".zip";
        try
        {
            Backup.Create(AppSettings.Folder, target);
            _saved.Text = T("Gesichert in {0}.", target);
        }
        catch (IOException ex) { _saved.Text = T("Das hat nicht geklappt: {0}", ex.Message); }
    }

    private async void OnBrowse(object sender, RoutedEventArgs e)
    {
        try
        {
            if (await Ui.PickFileAsync(".zip") is not { } path) return;
            _source.Text = path;
            Inspect();
        }
        catch (Exception ex) // Je nach Linux-Desktop fehlt der Dateidialog, und der Fehlertyp ist nicht festgelegt.
        {
            _found.Text = T("Der Dateidialog lässt sich nicht öffnen ({0}). Trag den Pfad von Hand ein.", ex.Message);
        }
    }

    private void Inspect()
    {
        _inspected = _source.Text.Trim();
        try
        {
            var contents = Backup.Inspect(_inspected);
            _found.Text = T("Gefunden: {0}, {1}, {2}", N(contents.Networks, "{0} Netz", "{0} Netze"), N(contents.Themes.Count, "{0} Theme", "{0} Themes"), N(contents.Scripts.Count, "{0} Skript", "{0} Skripte"))
                + (contents.HasBookmarks ? T(", Lesezeichen") : "") + (contents.HasWhitelist ? T(", Whitelist der Vorschau") : "") + T(". Deine jetzigen Einstellungen werden ersetzt und vorher gesichert.")
                + (contents.Scripts.Count > 0 ? T(" Skripte können auf deine Dateien zugreifen, übernimm also nur eigene Sicherungen: {0}{1}", string.Join(", ", contents.Scripts.Take(8)), (contents.Scripts.Count > 8 ? " …" : "")) : "")
                // Alle anzeigen, sonst ließe sich ein Befehl hinter vielen harmlosen verstecken.
                + (contents.Commands.Count > 0 ? "\n\n" + T("Diese Befehle und Nachrichten kommen mit und laufen nach dem Verbinden oder auf Tastendruck. Übernimm sie nur, wenn du sie kennst:") + "\n" + string.Join('\n', contents.Commands) : "");
            _apply.Visibility = Visibility.Visible;
        }
        catch (IOException ex)
        {
            _found.Text = ex.Message;
            _apply.Visibility = Visibility.Collapsed;
        }
    }

    private void OnApply(object sender, RoutedEventArgs e)
    {
        try { Backup.Stage(_inspected, AppSettings.Folder); }
        catch (IOException ex)
        {
            _found.Text = ex.Message;
            return;
        }
        WantsExit = true;
        Hide();
    }

    private static TextBlock Hint(string text) => new() { Text = text, FontSize = 12, Opacity = 0.75, TextWrapping = TextWrapping.Wrap };
}

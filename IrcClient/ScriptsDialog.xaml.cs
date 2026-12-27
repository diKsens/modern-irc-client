using IrcClient.Scripting;

namespace IrcClient;

public sealed partial class ScriptsDialog : ContentDialog, ITallDialog
{
    private readonly ScriptManager _scripts;
    private readonly AppSettings _settings;
    private string? _file;
    private string _saved = "";

    public ScriptsDialog(ScriptManager scripts, AppSettings settings)
    {
        _scripts = scripts;
        _settings = settings;
        InitializeComponent();
        foreach (var language in ScriptManager.Languages)
        {
            var item = new MenuFlyoutItem { Text = language.Name };
            item.Click += (_, _) => Create(language);
            NewMenu.Items.Add(item);
        }
        NewMenu.Items.Add(new MenuFlyoutSeparator());
        var systemInfo = ScriptManager.SystemInfo;
        var ready = new MenuFlyoutItem { Text = systemInfo.Name };
        ready.Click += (_, _) => Create(systemInfo, "systeminfo");
        NewMenu.Items.Add(ready);
        FilesView.ItemsSource = scripts.Files();
        FilesView.SelectedIndex = scripts.Files().Count > 0 ? 0 : -1;
        scripts.Changed += ShowState;
        Closed += (_, _) => scripts.Changed -= ShowState;
    }

    private bool IsDirty => _file is not null && Editor.Text.ReplaceLineEndings("\n") != _saved;

    private void OnFileSelected(object sender, SelectionChangedEventArgs e)
    {
        if (FilesView.SelectedItem is not string file || file == _file) return;
        if (IsDirty)
        {
            FilesView.SelectedItem = _file;
            ErrorText.Text = T("Bitte erst speichern. Mit \"Schließen\" verwirfst du die Änderungen.");
            return;
        }
        Try(() =>
        {
            _saved = File.ReadAllText(Path.Combine(_scripts.Folder, file)).ReplaceLineEndings("\n");
            _file = file;
            Editor.Text = _saved;
            Editor.IsEnabled = ActiveBox.IsEnabled = true;
            ShowState();
        });
    }

    private void Create(ScriptLanguage language, string name = "skript")
    {
        if (IsDirty)
        {
            ErrorText.Text = T("Bitte erst speichern.");
            return;
        }
        Try(() =>
        {
            Directory.CreateDirectory(_scripts.Folder);
            var number = 1;
            var file = name == "skript" ? $"skript1{language.Extension}" : name + language.Extension;
            while (File.Exists(Path.Combine(_scripts.Folder, file))) file = $"{name}{++number}{language.Extension}";
            File.WriteAllText(Path.Combine(_scripts.Folder, file), language.Template);
            _settings.DisabledScripts.Add(file); // Neue Skripte erst einschalten, wenn der Nutzer sie gelesen hat.
            _settings.Save();
            FilesView.ItemsSource = _scripts.Files();
            FilesView.SelectedItem = file;
        });
    }

    private void OnSave(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true; // Offen lassen, damit Fehler sichtbar sind.
        if (_file is null) return;
        Try(() =>
        {
            var text = Editor.Text.ReplaceLineEndings("\n");
            File.WriteAllText(Path.Combine(_scripts.Folder, _file), text);
            _saved = text;
            _scripts.Load(_settings.DisabledScripts);
        });
    }

    private void OnActiveClick(object sender, RoutedEventArgs e)
    {
        if (_file is null) return;
        _settings.DisabledScripts.RemoveAll(f => f.Equals(_file, StringComparison.OrdinalIgnoreCase));
        if (ActiveBox.IsChecked != true) _settings.DisabledScripts.Add(_file);
        _settings.Save();
        _scripts.Load(_settings.DisabledScripts);
    }

    private void OnTextChanged(object sender, TextChangedEventArgs e) => IsPrimaryButtonEnabled = IsDirty;

    private void ShowState()
    {
        ActiveBox.IsChecked = _file is not null && !_settings.DisabledScripts.Contains(_file, StringComparer.OrdinalIgnoreCase);
        ErrorText.Text = _file is null ? "" : _scripts.ErrorOf(_file) ?? "";
        IsPrimaryButtonEnabled = IsDirty;
    }

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        if (!Ui.OpenFolder(_scripts.Folder)) ErrorText.Text = _scripts.Folder;
    }

    private void Try(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ErrorText.Text = ex.Message; }
    }
}

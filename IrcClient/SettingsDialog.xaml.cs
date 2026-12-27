using System.Net;
using System.Net.Sockets;

namespace IrcClient;

public sealed partial class SettingsDialog : ContentDialog
{
    private readonly AppSettings _settings;

    private readonly Action<string> _preview;
    private readonly Updater _updater;

    /// <param name="preview">Zeigt ein Theme sofort an. Nach dem Dialog gilt wieder das gespeicherte.</param>
    public SettingsDialog(AppSettings settings, Updater updater, Action<string> preview)
    {
        _settings = settings;
        _updater = updater;
        _preview = preview;
        InitializeComponent();
        Tabs.SelectedItem = Tabs.Items[0];
        LoadThemes(settings.ThemeName);
        LoadLanguages(settings.Language);
        PreviewSwitch.IsOn = settings.ShowPreviews;
        PreviewImagesBox.IsChecked = settings.PreviewImages;
        PreviewVideosBox.IsChecked = settings.PreviewVideos;
        PreviewLinksBox.IsChecked = settings.PreviewLinks;
        PreviewTextsBox.IsChecked = settings.PreviewTexts;
        PreviewBouncerBox.IsChecked = settings.PreviewViaBouncer;
        SyncBox.IsChecked = settings.SyncViaBouncer;
        PreviewBox.SelectedIndex = (int)settings.Previews;
        OnPreviewToggled(this, new());
        ChatViewBox.SelectedIndex = settings.CompactChat ? 1 : 0;
        NotificationsBox.IsChecked = settings.Notifications;
        SoundBox.IsChecked = settings.Sound;
        JoinPartBox.SelectedIndex = (int)settings.JoinParts;
        KeywordsBox.Text = settings.Keywords;
        QuietBox.IsChecked = settings.QuietHours;
        QuietFromBox.Text = settings.QuietFrom;
        QuietToBox.Text = settings.QuietTo;
        LoggingBox.IsChecked = settings.Logging;
        LogEncryptedBox.IsChecked = settings.LogEncrypted;
        SecureOffersBox.IsChecked = settings.SecureOffers;
        SuggestionsBox.IsChecked = settings.Suggestions;
        RepliesBox.IsChecked = settings.ShowReplies;
        ShowTypingBox.IsChecked = settings.ShowTyping;
        SendTypingBox.IsChecked = settings.SendTyping;
        ShareUploadsBox.IsChecked = settings.ShareUploads;
        VersionText.Text = $"Modern IRC Client {updater.CurrentVersion}";
        UpdateBox.IsChecked = settings.AutoUpdate;
        DownloadBox.Text = settings.DownloadFolder;
        PortBox.Text = settings.DccPort > 0 ? settings.DccPort.ToString() : "";
        AddressBox.Text = settings.DccAddress;
    }

    private XamlRoot? _root;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _root = XamlRoot;
        if (_root is null) return;
        _root.Changed += OnRootChanged;
        Resize();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_root is not null) _root.Changed -= OnRootChanged;
        _root = null;
    }

    private void OnRootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => Resize();

    /// <summary>Der Dialog nimmt drei Viertel der Fensterbreite ein, in schmalen Fenstern fast die ganze. Die Höhe bleibt beim Wechsel der Tabs gleich.</summary>
    private void Resize()
    {
        if (_root is null) return;
        var window = _root.Size;
        var width = Math.Max(window.Width * 0.75, Math.Min(640, window.Width - 24));
        // Rand des Dialogs links und rechts, oben und unten dazu Titel und Knöpfe.
        Body.Width = Math.Max(0, width - 50);
        Body.Height = Math.Clamp(window.Height - 230, 160, 560);
    }

    private void OnTabSelected(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        FrameworkElement[] pages = [DesignTab, NotificationsTab, LogsTab, PreviewTab, FilesTab, ProgramTab];
        var selected = sender.Items.IndexOf(sender.SelectedItem);
        for (var i = 0; i < pages.Length; i++) pages[i].Visibility = Ui.Show(i == selected);
        Scroller.ChangeView(null, 0, null, true);
    }

    /// <summary>Zeigt den Tab, in dem eine Eingabe nicht passt, und dort den Hinweis.</summary>
    private void ShowProblem(int tab, TextBlock hint, string text)
    {
        Tabs.SelectedItem = Tabs.Items[tab];
        hint.Text = text;
        DispatcherQueue.TryEnqueue(() => hint.StartBringIntoView());
    }

    /// <summary>Danach soll der Dialog für Sicherungen kommen, es kann immer nur einer offen sein.</summary>
    public bool WantsBackup { get; private set; }

    /// <summary>Danach soll der Dialog für Tastenkürzel kommen.</summary>
    public bool WantsShortcuts { get; private set; }

    private void OnShortcuts(object sender, RoutedEventArgs e)
    {
        if (!TrySave()) return;
        WantsShortcuts = true;
        Hide();
    }

    /// <summary>Danach sollen die Upload-Server kommen.</summary>
    public bool WantsUploadServers { get; private set; }

    private void OnUploadServers(object sender, RoutedEventArgs e)
    {
        if (!TrySave()) return;
        WantsUploadServers = true;
        Hide();
    }

    /// <summary>Danach soll der Dialog für die Whitelist der Vorschau kommen.</summary>
    public bool WantsWhitelist { get; private set; }

    private void OnWhitelist(object sender, RoutedEventArgs e)
    {
        if (!TrySave()) return;
        WantsWhitelist = true;
        Hide();
    }

    /// <summary>Danach soll der Theme-Editor kommen.</summary>
    public bool WantsThemeEditor { get; private set; }

    private void OnEditTheme(object sender, RoutedEventArgs e)
    {
        if (!TrySave()) return;
        WantsThemeEditor = true;
        Hide();
    }

    public bool WantsMyUploads { get; private set; }

    private void OnMyUploads(object sender, RoutedEventArgs e)
    {
        if (!TrySave()) return;
        WantsMyUploads = true;
        Hide();
    }

    /// <summary>Danach soll der Fehlerbericht kommen.</summary>
    public bool WantsProblemReport { get; private set; }

    private void OnProblemReport(object sender, RoutedEventArgs e)
    {
        if (!TrySave()) return;
        WantsProblemReport = true;
        Hide();
    }

    private void OnBackup(object sender, RoutedEventArgs e)
    {
        if (!TrySave()) return;
        WantsBackup = true;
        Hide();
    }

    private void OnSave(ContentDialog sender, ContentDialogButtonClickEventArgs args) => args.Cancel = !TrySave();

    private bool TrySave()
    {
        if (!Attention.TryParseTime(QuietFromBox.Text, out _) || !Attention.TryParseTime(QuietToBox.Text, out _))
        {
            ShowProblem(1, AttentionHint, T("Gib die Ruhezeit als Uhrzeit an, zum Beispiel 22:00."));
            return false;
        }
        var port = 0;
        var address = AddressBox.Text.Trim();
        var error = PortBox.Text.Trim().Length > 0 && !(int.TryParse(PortBox.Text.Trim(), out port) && port is >= 1024 and <= 65535) ? T("Der Port muss zwischen 1024 und 65535 liegen.")
            : address.Length > 0 && !(IPAddress.TryParse(address, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork) ? T("Die Adresse ist keine gültige IPv4-Adresse.")
            : !Path.IsPathFullyQualified(DownloadBox.Text.Trim()) ? T("Gib den Ordner für empfangene Dateien mit vollem Pfad an.")
            : null;
        if (error is not null)
        {
            ShowProblem(4, DccHint, error);
            return false;
        }

        _settings.AutoUpdate = UpdateBox.IsChecked == true;
        _settings.DownloadFolder = DownloadBox.Text.Trim();
        _settings.DccPort = port;
        _settings.DccAddress = address;
        _settings.ThemeName = SelectedTheme ?? ThemeManager.System;
        _settings.Language = SelectedLanguage;
        _settings.ShowPreviews = PreviewSwitch.IsOn;
        _settings.PreviewImages = PreviewImagesBox.IsChecked == true;
        _settings.PreviewVideos = PreviewVideosBox.IsChecked == true;
        _settings.PreviewLinks = PreviewLinksBox.IsChecked == true;
        _settings.PreviewTexts = PreviewTextsBox.IsChecked == true;
        _settings.PreviewViaBouncer = PreviewBouncerBox.IsChecked == true;
        _settings.SyncViaBouncer = SyncBox.IsChecked == true;
        _settings.Previews = (PreviewMode)Math.Max(0, PreviewBox.SelectedIndex);
        _settings.CompactChat = ChatViewBox.SelectedIndex == 1;
        _settings.Notifications = NotificationsBox.IsChecked == true;
        _settings.Sound = SoundBox.IsChecked == true;
        _settings.JoinParts = (JoinPartMode)Math.Max(0, JoinPartBox.SelectedIndex);
        _settings.Keywords = KeywordsBox.Text.Trim();
        _settings.QuietHours = QuietBox.IsChecked == true;
        _settings.QuietFrom = QuietFromBox.Text.Trim();
        _settings.QuietTo = QuietToBox.Text.Trim();
        _settings.Logging = LoggingBox.IsChecked == true;
        _settings.LogEncrypted = LogEncryptedBox.IsChecked == true;
        _settings.SecureOffers = SecureOffersBox.IsChecked == true;
        _settings.Suggestions = SuggestionsBox.IsChecked == true;
        _settings.ShareUploads = ShareUploadsBox.IsChecked == true;
        _settings.ShowReplies = RepliesBox.IsChecked == true;
        _settings.ShowTyping = ShowTypingBox.IsChecked == true;
        _settings.SendTyping = SendTypingBox.IsChecked == true;
        _settings.Save();
        return true;
    }

    /// <summary>Der erste Eintrag folgt dem System.</summary>
    private void LoadLanguages(string selected)
    {
        LanguageBox.ItemsSource = new[] { T("Wie das System") }.Concat(Texts.Available.Select(l => l.Name)).ToList();
        LanguageBox.SelectedIndex = Texts.Available.Select(l => l.Code).ToList().IndexOf(selected) + 1;
    }

    private string SelectedLanguage => LanguageBox.SelectedIndex > 0 ? Texts.Available[LanguageBox.SelectedIndex - 1].Code : "";

    private void OnLanguageSelected(object sender, SelectionChangedEventArgs e)
    {
        var next = SelectedLanguage.Length > 0 ? SelectedLanguage : Texts.Match(System.Globalization.CultureInfo.CurrentUICulture);
        LanguageHint.Visibility = next == Texts.Language ? Visibility.Collapsed : Visibility.Visible;
    }

    private List<string> _themes = [];

    private string? SelectedTheme => ThemeBox.SelectedIndex >= 0 ? _themes[ThemeBox.SelectedIndex] : null;

    private void LoadThemes(string? selected)
    {
        var custom = ThemeManager.Custom(out var errors).Select(t => t.Name);
        var names = new[] { ThemeManager.System, ThemeManager.Light, ThemeManager.Dark }.Concat(ColorTheme.BuiltIn.Select(t => t.Name)).Concat(custom).Distinct().ToList();
        _themes = names;
        ThemeBox.ItemsSource = names.Select(T).ToList();
        ThemeBox.SelectedIndex = Math.Max(0, selected is null ? 0 : names.IndexOf(selected));
        if (errors.Count > 0) ShowThemeHint(string.Join("\n", errors));
    }

    private void OnThemeSelected(object sender, SelectionChangedEventArgs e)
    {
        if (SelectedTheme is { } name) _preview(name);
    }

    private void ShowThemeHint(string text)
    {
        ThemeHint.Text = text;
        ThemeHint.Visibility = Visibility.Visible;
    }

    private void OnPreviewToggled(object sender, RoutedEventArgs e) =>
        PreviewOptions.Visibility = PreviewSwitch.IsOn ? Visibility.Visible : Visibility.Collapsed;

    private async void OnCheckUpdates(object sender, RoutedEventArgs e)
    {
        UpdateButton.IsEnabled = false;
        UpdateHint.Visibility = Visibility.Visible;
        UpdateHint.Text = T("Suche läuft …");
        UpdateHint.Text = await _updater.CheckAsync();
        UpdateButton.IsEnabled = true;
    }

    private void OnOpenLogs(object sender, RoutedEventArgs e)
    {
        if (!Ui.OpenFolder(AppSettings.LogFolder)) ((Button)sender).Content = AppSettings.LogFolder;
    }
}

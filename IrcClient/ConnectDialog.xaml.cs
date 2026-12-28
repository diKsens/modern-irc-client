using System.Collections.ObjectModel;

namespace IrcClient;

/// <summary>Ein Eintrag der Netzliste, dessen Titel beim Tippen mitläuft.</summary>
public sealed class NetworkEntry(NetworkSettings network) : Observable
{
    private string _title = network.Name;

    public NetworkSettings Network { get; } = network;
    public string Title { get => _title; set => Set(ref _title, value); }

    /// <summary>Server und TLS beim Öffnen des Dialogs. Ändern sie sich, gilt ein gespeichertes Passwort nicht ohne Weiteres.</summary>
    public (string Host, bool UseTls) Original { get; } = (network.Host, network.UseTls);
    /// <summary>Gerade eingetippt, sonst leer.</summary>
    public string AccountPassword { get; set; } = "";
    public string ServerPassword { get; set; } = "";
    public bool SavesPasswords { get; set; } = network.PasswordId.Length > 0;
}

public sealed partial class ConnectDialog : ContentDialog, IPagedDialog
{
    private readonly AppSettings _settings;
    private readonly ObservableCollection<NetworkEntry> _entries = [];
    private NetworkEntry? _selected;
    private readonly HashSet<NetworkEntry> _acceptsPlainPassword = [];
    private bool _acceptsLeftovers;
    private bool _isSaving;

    /// <summary>Nur eine Seite: So wird das Fenster so hoch wie das Formular, nicht höher.</summary>
    public IReadOnlyList<FrameworkElement> PageList => [(FrameworkElement)Content];

    // Längere Teile des Formulars erreicht man mit der Bildlaufleiste.
    public event Action? PagesChanged { add { } remove { } }

    public ConnectDialog(AppSettings settings)
    {
        _settings = settings;
        InitializeComponent();
        foreach (var network in settings.Networks) _entries.Add(MakeEntry(network));
        NetworksView.ItemsSource = _entries;
        NetworksView.SelectedItem = _entries.FirstOrDefault();
        ShowSelected();
        Opened += (_, _) => ChannelsBox.Focus(FocusState.Programmatic); // Damit Enter sofort verbindet.
    }

    /// <summary>Gesetzt, wenn der Nutzer mit dem gewählten Netz verbinden möchte.</summary>
    public (NetworkSettings Network, IrcSessionOptions Options)? Result { get; private set; }

    // Kopien, damit "Abbrechen" nichts verändert.
    private static NetworkEntry MakeEntry(NetworkSettings n) => new(n.Copy());

    private void OnNetworkSelected(object sender, SelectionChangedEventArgs e)
    {
        if (NetworksView.SelectedItem == _selected) return;
        Store();
        ShowSelected();
    }

    private void ShowSelected()
    {
        _selected = NetworksView.SelectedItem as NetworkEntry;
        Form.Visibility = _selected is null ? Visibility.Collapsed : Visibility.Visible;
        RemoveButton.IsEnabled = IsPrimaryButtonEnabled = _selected is not null;
        ErrorText.Visibility = Visibility.Collapsed;
        if (_selected?.Network is not { } network) return;

        NameBox.Text = network.Name;
        HostBox.Text = network.Host;
        PortBox.Text = network.Port.ToString();
        TlsBox.IsChecked = network.UseTls;
        NickBox.Text = network.Nick;
        ChannelsBox.Text = network.Channels;
        AutoConnectBox.IsChecked = network.AutoConnect;
        AccountBox.Text = network.Account;
        SaslBox.IsChecked = network.UseSasl;
        RulesEditor.Load(network.Rules ?? [], _entries.Where(e => e != _selected).SelectMany(e => e.Network.Rules ?? []));
        AccountPasswordBox.Password = _selected.AccountPassword;
        ServerPasswordBox.Password = _selected.ServerPassword;
        CertificateBox.IsChecked = network.UseCertificate;
        ShowFingerprint();
        SavePasswordsBox.IsChecked = _selected.SavesPasswords;
        SavedHint.Visibility = Ui.Show(network.PasswordId.Length > 0);
    }

    private void Store()
    {
        if (_selected?.Network is not { } network) return;
        network.Host = HostBox.Text.Trim();
        network.Name = NameBox.Text.Trim() is { Length: > 0 } name ? name : network.Host;
        network.Port = int.TryParse(PortBox.Text, out var port) ? port : 0;
        network.UseTls = TlsBox.IsChecked == true;
        network.Nick = NickBox.Text.Trim();
        network.Channels = ChannelsBox.Text.Trim();
        network.Account = AccountBox.Text.Trim();
        network.UseSasl = SaslBox.IsChecked == true;
        network.Rules = RulesEditor.Rules;
        network.AutoConnect = AutoConnectBox.IsChecked == true;
        network.UseCertificate = CertificateBox.IsChecked == true;
        (_selected.AccountPassword, _selected.ServerPassword) = (AccountPasswordBox.Password, ServerPasswordBox.Password);
        _selected.SavesPasswords = SavePasswordsBox.IsChecked == true;
    }

    private void OnCertificateChanged(object sender, RoutedEventArgs e)
    {
        if (_selected?.Network is not { } network) return;
        network.UseCertificate = CertificateBox.IsChecked == true;
        ShowFingerprint();
    }

    private async void OnImportCertificate(object sender, RoutedEventArgs e)
    {
        if (_selected?.Network is not { } network) return;
        try
        {
            if (await Ui.PickFileAsync(".pem", "*") is not { } path) return;
            // Währenddessen kann ein anderes Netz gewählt worden sein.
            if (_selected?.Network != network) return;
            network.Certificate = ClientCertificate.Import(path, AppSettings.CertificateFolder);
            network.UseCertificate = true;
            CertificateBox.IsChecked = true;
            ShowFingerprint();
        }
        catch (Exception ex) { ShowError(ex.Message); } // Auch ein fehlender Dateidialog unter Linux.
    }

    /// <summary>Erzeugt beim ersten Einschalten ein Zertifikat und zeigt seinen Fingerabdruck.</summary>
    private void ShowFingerprint()
    {
        FingerprintPanel.Visibility = Visibility.Collapsed;
        if (_selected?.Network is not { UseCertificate: true } network) return;
        try
        {
            if (!File.Exists(network.CertificatePath)) // Auch nach dem Zurückspielen einer Sicherung auf einem anderen Rechner
            {
                var name = Guid.NewGuid().ToString("N") + ".pem";
                ClientCertificate.Create(Path.Combine(AppSettings.CertificateFolder, name));
                network.Certificate = name;
            }
            FingerprintBox.Text = ClientCertificate.Fingerprint(network.CertificatePath);
            FingerprintPanel.Visibility = Visibility.Visible;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ShowError(ex.Message); }
    }

    private void OnNameChanged(object sender, TextChangedEventArgs e)
    {
        if (_selected is not null) _selected.Title = NameBox.Text;
    }

    private void OnAdd(object sender, RoutedEventArgs e)
    {
        Store();
        var entry = MakeEntry(new NetworkSettings { Name = T("Neues Netz"), Nick = _selected?.Network.Nick ?? "" });
        _entries.Add(entry);
        NetworksView.SelectedItem = entry;
    }

    /// <summary>Legt für jedes Netz des Bouncers einen Eintrag an. Alle teilen sich das neue Zertifikat.</summary>
    private async void OnPair(object sender, RoutedEventArgs e)
    {
        var host = PairHostBox.Text.Trim();
        PairError.Visibility = Visibility.Collapsed;
        if (host.Length == 0 || !int.TryParse(PairPortBox.Text, out var port) || port is < 1 or > 65535)
        {
            ShowPairError(T("Gib Adresse, Port und Code ein."));
            return;
        }

        PairButton.IsEnabled = false;
        var certificate = Guid.NewGuid().ToString("N") + ".pem";
        var path = Path.Combine(AppSettings.CertificateFolder, certificate);
        var paired = false;
        try
        {
            ClientCertificate.Create(path);
            var pairing = await BouncerPairing.PairAsync(host, port, PairCodeBox.Text, path, Environment.MachineName, CancellationToken.None);
            paired = true;
            Store();
            NetworkEntry? first = null;
            foreach (var network in pairing.Networks)
            {
                var entry = MakeEntry(new NetworkSettings
                {
                    Name = $"{network.Name} ({host})", Host = host, Port = port, UseTls = true, Nick = network.Nick,
                    Account = $"{pairing.User}/{network.Name}", UseSasl = true, UseCertificate = true, Certificate = certificate, Rules = [],
                });
                _entries.Add(entry);
                first ??= entry;
            }
            // Noch ohne Netz: ein Eintrag nur mit dem Nutzer, das erste Netz entsteht dann unter „Bouncer verwalten“.
            if (first is null)
            {
                first = MakeEntry(new NetworkSettings
                {
                    Name = $"Bouncer ({host})", Host = host, Port = port, UseTls = true,
                    Nick = NetworkSettings.CheckNick(pairing.User) is null ? pairing.User : "user",
                    Account = pairing.User, UseSasl = true, UseCertificate = true, Certificate = certificate, Rules = [],
                });
                _entries.Add(first);
                ShowError(T("Beim Bouncer ist noch kein Netz eingerichtet. Verbinde dich und lege es unter „Bouncer verwalten“ an."));
            }
            PairCodeBox.Text = "";
            PairFlyout.Hide();
            NetworksView.SelectedItem = first;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ShowPairError(ex.Message); }
        finally
        {
            PairButton.IsEnabled = true;
            if (!paired && File.Exists(path)) File.Delete(path);
        }
    }

    private void ShowPairError(string error)
    {
        PairError.Text = error;
        PairError.Visibility = Visibility.Visible;
    }

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        if (_selected is not { } entry) return;
        var index = _entries.IndexOf(entry);
        _selected = null; // Sonst würde Store() den gelöschten Eintrag noch einmal speichern.
        _entries.Remove(entry);
        NetworksView.SelectedItem = _entries.Count > 0 ? _entries[Math.Min(index, _entries.Count - 1)] : null;
        ShowSelected();
    }

    private async void OnSave(ContentDialog sender, ContentDialogButtonClickEventArgs args) => await SaveAsync(args, connects: false);

    private async void OnConnect(ContentDialog sender, ContentDialogButtonClickEventArgs args) => await SaveAsync(args, connects: true);

    private async Task SaveAsync(ContentDialogButtonClickEventArgs args, bool connects)
    {
        if (_isSaving)
        {
            args.Cancel = true;
            return;
        }
        // Der Schlüsselbund kann nach seinem Passwort fragen, solange bleibt der Dialog offen.
        var deferral = args.GetDeferral();
        _isSaving = true;
        try { args.Cancel = !await SaveAllAsync(connects); }
        catch (IOException ex)
        {
            ShowError(ex.Message);
            args.Cancel = true;
        }
        finally
        {
            _isSaving = false;
            deferral.Complete();
        }
    }

    private void ShowError(string error)
    {
        ErrorText.Text = error;
        ErrorText.Visibility = Visibility.Visible;
    }

    /// <exception cref="IOException">Der Passwortspeicher geht nicht.</exception>
    private async Task<bool> SaveAllAsync(bool connects)
    {
        Store();
        ErrorText.Visibility = Visibility.Collapsed;
        RulesEditor.ShowInvalid(); // Nimmt auch Meldungen zurück, die inzwischen erledigt sind.
        foreach (var entry in _entries)
        {
            var error = Check(entry.Network);
            if (error is null && entry.Network.Rules?.Any(r => r.Check() is not null) != true) continue;
            NetworksView.SelectedItem = entry;
            if (error is not null) ShowError(error);
            else RulesEditor.ShowInvalid();
            return false;
        }

        var connecting = connects ? _selected : null;
        var entries = _entries.ToList();
        var passwords = new Dictionary<NetworkEntry, SavedPasswords>();
        var changed = new List<NetworkEntry>();
        foreach (var entry in entries)
        {
            var network = entry.Network;
            var isTyped = entry.AccountPassword.Length + entry.ServerPassword.Length > 0;
            var isMoved = entry.Original != (network.Host, network.UseTls);
            if (!entry.SavesPasswords && entry != connecting) continue;

            SavedPasswords? saved = null;
            if (entry.SavesPasswords && network.PasswordId.Length > 0 && (isTyped || isMoved || entry == connecting))
            {
                try
                {
                    saved = await Task.Run(() => SavedPasswords.Load(network.PasswordId));
                    // Ob ohne TLS, fragt der Dialog gleich selbst.
                    if (saved.Refuse(network.Host, useTls: true) is { } reason) throw new IOException(reason);
                }
                catch (IOException ex) when (!isTyped)
                {
                    NetworksView.SelectedItem = entry;
                    ShowError(T("{0} Oder schalte das Speichern für dieses Netz ab.", ex.Message));
                    return false;
                }
                catch (IOException) { saved = null; } // Das neue Passwort ersetzt das alte.
            }

            var current = new SavedPasswords(network.Host, !network.UseTls,
                entry.AccountPassword.Length > 0 ? entry.AccountPassword : saved?.Account ?? "",
                entry.ServerPassword.Length > 0 ? entry.ServerPassword : saved?.Server ?? "");
            if (current.IsEmpty) continue;
            if (!network.UseTls && (isTyped || saved?.AllowsPlain != true) && _acceptsPlainPassword.Add(entry))
            {
                NetworksView.SelectedItem = entry;
                ShowError(T("Ohne TLS geht dein Passwort lesbar durchs Netz. Schalte TLS ein (meist Port 6697) oder klick noch einmal auf {0}, um es trotzdem zu senden.", (connects ? T("Verbinden") : T("Speichern"))));
                return false;
            }
            passwords[entry] = current;
            if (entry.SavesPasswords && current != saved) changed.Add(entry);
        }

        foreach (var entry in changed)
        {
            var id = entry.Network.PasswordId is { Length: > 0 } known ? known : Guid.NewGuid().ToString("N");
            await Task.Run(() => passwords[entry].Save(id));
            entry.Network.PasswordId = id;
        }
        foreach (var entry in entries.Where(e => !e.SavesPasswords)) entry.Network.PasswordId = "";
        if (!await DeleteUnusedAsync([.. entries.Select(e => e.Network.PasswordId)])) return false;

        _settings.Networks = [.. entries.Select(e => e.Network)];
        _settings.Save();
        if (connecting is not null)
            Result = (connecting.Network, connecting.Network.ToOptions(passwords.GetValueOrDefault(connecting)?.Server, passwords.GetValueOrDefault(connecting)?.Account));
        return true;
    }

    /// <summary>Löscht Passwörter von Netzen, die es nicht mehr gibt oder die nicht mehr speichern sollen.</summary>
    private async Task<bool> DeleteUnusedAsync(HashSet<string> used)
    {
        try
        {
            foreach (var id in _settings.Networks.Select(n => n.PasswordId).Where(i => i.Length > 0 && !used.Contains(i)).ToList())
                await Task.Run(() => PasswordVault.Delete(id));
            return true;
        }
        catch (IOException ex) when (!_acceptsLeftovers)
        {
            _acceptsLeftovers = true;
            ShowError(T("Das gespeicherte Passwort ließ sich nicht löschen. {0} Klick noch einmal, um trotzdem weiterzumachen.", ex.Message));
            return false;
        }
        catch (IOException) { return true; }
    }

    private static string? Check(NetworkSettings n) =>
        n.Host.Length == 0 || n.Host.Contains(' ') ? T("Bitte einen Server angeben.") :
        n.Port is < 1 or > 65535 ? T("Der Port muss zwischen 1 und 65535 liegen.") :
        n.Account.Any(char.IsWhiteSpace) ? T("Der Kontoname darf keine Leerzeichen enthalten.") :
        NetworkSettings.CheckNick(n.Nick);
}

using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace IrcClient;

/// <summary>
/// Verwaltet den eigenen Bouncer: seine Netze, Geräte, Dateiannahme und Skripte. Jede Aktion geht sofort an den Bouncer.
/// </summary>
public sealed partial class BouncerDialog : ContentDialog, ITallDialog
{
    private readonly IrcSession _session;
    /// <summary>Legt ein neues Netz auch als Eintrag im Client an, null, wenn das bei dieser Anmeldung nicht geht.</summary>
    private readonly Action<string, string>? _addToClient;
    /// <summary>Zieht die Einträge im Client nach, wenn ein Netz umbenannt (neuer Name) oder entfernt (null) wurde. Null, wenn das nicht geht.</summary>
    private readonly Action<string, string?>? _moveInClient;
    /// <summary>Über dieses Netz läuft die Verbindung, mit der hier verwaltet wird.</summary>
    private readonly string? _own;
    /// <summary>Für das erste Netz eines Nutzers: Der Bouncer trennt danach, die Verbindung im Client zieht in das Netz um.</summary>
    private readonly Action<string, string>? _firstNetwork;

    private BouncerState _state = new([], []);
    /// <summary>Das gewählte Netz, null beim Anlegen eines neuen.</summary>
    private BouncerNetwork? _network;
    private bool _busy, _filling;

    private readonly SelectorBar _tabs = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private readonly ComboBox _networks = new() { Header = T("Netz"), HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Button _new = Sections.Button("\uE710", T("Neues Netz"));
    /// <summary>Wer kein Admin ist, wählt ein neues Netz hier aus.</summary>
    private readonly ComboBox _choice = new() { Header = T("Netz zur Auswahl"), HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _roleHint = Hint("");
    private List<BouncerOffer> _offers = [];
    private readonly Grid _picker;
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Foreground = Ui.AlertBrush, IsTextSelectionEnabled = true };
    private readonly TextBlock _done = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private readonly StackPanel _networkTab = new() { Spacing = 12 }, _deviceTab = new() { Spacing = 12 }, _fileTab = new() { Spacing = 12 }, _scriptTab = new() { Spacing = 12 };
    private readonly ScrollViewer _scroller;

    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, Opacity = 0.75 };
    private readonly TextBox _name = Field(T("Name")), _host = Field(T("Serveradresse")), _port = Field(T("Port"));
    private readonly CheckBox _tls = new() { Content = T("Verschlüsselt (TLS)") };
    private readonly TextBox _fallbacks = new() { Header = T("Ersatzserver, einer je Zeile"), PlaceholderText = "irc.example.net:+6697", AcceptsReturn = true, MinHeight = 62, MaxHeight = 110 };
    private readonly TextBox _nick = Field(T("Nick")), _realName = Field(T("Name (Realname)")), _account = Field(T("Kontoname"));
    private readonly PasswordBox _accountPassword = new() { Header = T("Kontopasswort") }, _serverPassword = new() { Header = T("Serverpasswort") };
    private readonly CheckBox _dropAccountPassword = new() { Content = T("Kontopasswort löschen") }, _dropServerPassword = new() { Content = T("Serverpasswort löschen") };
    private readonly TextBox _autoOp = Field(T("Auto-OP in diesen Channels"), "#channel1 #channel2"), _opService = Field(T("Operator anfordern bei")), _opText = Field(T("Mit dieser Nachricht"));
    private readonly ComboBox _away = new() { Header = T("Abwesend melden, wenn kein Gerät verbunden ist"), HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox _awayText = new() { PlaceholderText = T("Abwesenheitstext") };
    private readonly CheckBox _keepNick = new() { Content = T("Eigenen Nick zurückholen, sobald er frei ist") };
    private readonly CheckBox _addEntry = new() { Content = T("Auch im Client als Netz anlegen und verbinden"), IsChecked = true };
    private readonly Button _save = new() { Content = T("Speichern"), Style = (Style)Application.Current.Resources["AccentButtonStyle"] },
        _reconnect = Sections.Button("\uE72C", T("Neu verbinden")), _remove = Sections.Button("\uE74D", T("Netz entfernen"));
    private readonly Border _channelPart = Sections.Card(T("Channels"));
    private readonly StackPanel _channels = new() { Spacing = 2 };
    private readonly TextBox _channel = new() { PlaceholderText = "#channel" }, _key = new() { PlaceholderText = T("Schlüssel, falls nötig") };

    private readonly StackPanel _devices = new() { Spacing = 2 };
    private readonly TextBox _code = new() { IsReadOnly = true, Visibility = Visibility.Collapsed, FontSize = 20 };
    private readonly StackPanel _accept = new() { Spacing = 2 }, _files = new() { Spacing = 2 };
    private readonly TextBox _mask = new() { PlaceholderText = T("Nick, nick!nutzer@host oder account:name") };
    private readonly TextBox _scripts = new() { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 120 };

    public BouncerDialog(IrcSession session, string? current, Action<string, string>? addToClient, Action<string, string?>? moveInClient,
        Action<string, string>? firstNetwork = null)
    {
        (_own, _moveInClient, _firstNetwork) = (current, moveInClient, firstNetwork);
        _session = session;
        _addToClient = addToClient;
        Title = T("Bouncer verwalten");
        CloseButtonText = T("Schließen");

        foreach (var text in new[] { T("Netze"), T("Geräte"), T("Dateien"), T("Skripte") }) _tabs.Items.Add(new SelectorBarItem { Text = text });
        _tabs.SelectionChanged += (_, _) => ShowTab();
        AutomationProperties.SetName(_networks, T("Netz"));
        _networks.SelectionChanged += (_, _) =>
        {
            if (_filling || _networks.SelectedIndex < 0) return;
            if (KeepsScript())
            {
                _filling = true;
                _networks.SelectedIndex = _state.Networks.FindIndex(n => n.Name == _network?.Name);
                _filling = false;
                return;
            }
            Fill(_state.Networks[_networks.SelectedIndex]);
            _ = RunAsync(() => LoadScriptsAsync());
        };
        _new.Click += (_, _) =>
        {
            if (KeepsScript()) return;
            CloseEditor();
            _filling = true;
            _networks.SelectedIndex = -1;
            _filling = false;
            Fill(null);
            _tabs.SelectedItem = _tabs.Items[0];
            (Restricted ? (Control)_choice : _name).Focus(FocusState.Programmatic);
        };
        AutomationProperties.SetName(_choice, T("Netz zur Auswahl"));
        _choice.SelectionChanged += (_, _) => ApplyOffer();
        _new.VerticalAlignment = VerticalAlignment.Bottom;
        _picker = Stretched(_networks, _new);

        BuildNetworkTab();
        BuildDeviceTab();
        BuildFileTab();
        BuildScriptTab();

        _scroller = new ScrollViewer
        {
            Content = new StackPanel { Padding = new(0, 0, 14, 0), MaxWidth = 760, Children = { _networkTab, _deviceTab, _fileTab, _scriptTab } },
        };
        var head = new StackPanel { Spacing = 8, MaxWidth = 760, Children = { new Viewbox { StretchDirection = StretchDirection.DownOnly, Child = _tabs }, _picker, _error, _done } };
        // Die Liste bekommt, was in der Höhe übrig ist, damit sie bis unten erreichbar bleibt.
        var body = new Grid { RowSpacing = 8, RowDefinitions = { new() { Height = GridLength.Auto }, new() }, Children = { head, _scroller } };
        Grid.SetRow(_scroller, 1);
        Content = body;
        _tabs.SelectedItem = _tabs.Items[0];
        Fill(null);
        Opened += async (_, _) => await RunAsync(() => LoadAsync(current));
    }

    private void BuildNetworkTab()
    {
        foreach (var text in new[] { T("Mit dem Standardtext"), T("Mit eigenem Text"), T("Gar nicht") }) _away.Items.Add(text);
        _away.SelectionChanged += (_, _) => _awayText.Visibility = Ui.Show(_away.SelectedIndex == 1);
        AutomationProperties.SetName(_awayText, T("Abwesenheitstext"));
        _save.Click += async (_, _) => await RunAsync(SaveAsync);
        _reconnect.Click += async (_, _) => await RunAsync(async () =>
        {
            await AskAsync("reconnect", ("network", _network!.Name));
            await LoadAsync(_network.Name, keepForm: true);
            Done(T("Der Bouncer verbindet neu."));
        });
        Confirm(_remove, T("Netz samt Einstellungen beim Bouncer entfernen"), async () =>
        {
            if (KeepsScript()) return;
            var name = _network!.Name;
            await AskAsync("removeNetwork", ("network", name));
            if (Moved(name, null)) return;
            await LoadAsync(null);
            Done(_moveInClient is null ? T("{0} ist beim Bouncer entfernt. Den Eintrag im Client kannst du über „Netze“ löschen.", name) : T("{0} ist entfernt.", name));
        });

        var add = Sections.Button("\uE710", T("Beitreten"));
        add.Click += async (_, _) =>
        {
            var channel = _channel.Text.Trim();
            if (channel.Length == 0 || _network is null) return;
            if (!"#&+!".Contains(channel[0])) channel = "#" + channel;
            await RunAsync(async () =>
            {
                await AskAsync("join", ("network", _network.Name), ("channel", channel), ("key", _key.Text.Trim()));
                _channel.Text = _key.Text = "";
                await LoadAsync(_network.Name, keepForm: true);
            });
        };
        var refresh = Sections.Button("\uE72C", T("Aktualisieren"));
        refresh.Click += async (_, _) => await RunAsync(() => LoadAsync(_network?.Name, keepForm: true));
        AutomationProperties.SetName(_channel, T("Channel"));
        AutomationProperties.SetName(_key, T("Schlüssel"));
        var channelRows = (StackPanel)_channelPart.Child;
        channelRows.Children.Add(_channels);
        channelRows.Children.Add(Stretched(Columns(_channel, _key), add));
        channelRows.Children.Add(refresh);

        foreach (var child in new UIElement[]
        {
            _status,
            Sections.Card(T("Server"), _roleHint, _choice, _name, Columns(_host, _port), _tls, _fallbacks, Hint(T("Ein + vor dem Port heißt TLS. Die Ersatzserver kommen der Reihe nach dran, wenn der erste nicht antwortet."))),
            Sections.Card(T("Anmeldung"), Columns(_nick, _realName), Columns(_account, _accountPassword), _dropAccountPassword, _serverPassword, _dropServerPassword),
            Sections.Card(T("Operator und Abwesenheit"), _autoOp, Columns(_opService, _opText), _away, _awayText, _keepNick),
            _addEntry, Sections.Buttons(_save, _reconnect, _remove), _channelPart,
        }) _networkTab.Children.Add(child);
    }

    private void BuildDeviceTab()
    {
        var pair = Sections.Button("\uE8D7", T("Code für ein neues Gerät erzeugen"));
        pair.Click += async (_, _) => await RunAsync(async () =>
        {
            var answer = await AskAsync("pair");
            _code.Text = answer.TryGetProperty("code", out var code) ? code.GetString() ?? "" : "";
            _code.Visibility = Ui.ShowText(_code.Text);
            Done(T("Der Code gilt einmal und 10 Minuten lang. Auf dem neuen Gerät: „Netze“, dann „Mit Bouncer koppeln“."));
        });
        AutomationProperties.SetName(_code, T("Einmal-Code"));
        _deviceTab.Children.Add(Sections.Card(T("Gekoppelte Geräte"), _devices, pair, _code));
    }

    private void BuildFileTab()
    {
        var add = Sections.Button("\uE73E", T("Erlauben"));
        add.Click += async (_, _) =>
        {
            var mask = _mask.Text.Trim();
            if (mask.Length == 0 || _network is null) return;
            await RunAsync(async () =>
            {
                await AskAsync("accept", ("network", _network.Name), ("mask", mask), ("add", true));
                _mask.Text = "";
                await LoadAsync(_network.Name, keepForm: true);
            });
        };
        AutomationProperties.SetName(_mask, T("Absender"));
        _fileTab.Children.Add(Sections.Card(T("Absender"),
            Hint(T("Von diesen Absendern nimmt der Bouncer Dateien an, während kein Gerät verbunden ist. Gilt je Netz.")), _accept, Stretched(_mask, add)));
        _fileTab.Children.Add(Sections.Card(T("Angenommene Dateien"), _files));
    }

    private void ShowTab()
    {
        var tab = _tabs.SelectedItem is { } item ? _tabs.Items.IndexOf(item) : 0;
        _networkTab.Visibility = Ui.Show(tab == 0);
        _deviceTab.Visibility = Ui.Show(tab == 1);
        _fileTab.Visibility = Ui.Show(tab == 2);
        _scriptTab.Visibility = Ui.Show(tab == 3);
        _picker.Visibility = Ui.Show(tab != 1);
        _new.Visibility = Ui.Show(tab == 0);
        _error.Visibility = _done.Visibility = Visibility.Collapsed;
        _scroller?.ChangeView(null, 0, null, disableAnimation: true);
        // Nach "Neues Netz" gehören die anderen Reiter wieder zu einem vorhandenen.
        if (tab != 0 && _network is null && _state.Networks.Count > 0) _networks.SelectedIndex = 0;
    }

    /// <param name="select">Name des Netzes, das danach gewählt sein soll.</param>
    /// <param name="keepForm">Lässt noch nicht gespeicherte Eingaben stehen.</param>
    private async Task LoadAsync(string? select, bool keepForm = false)
    {
        _state = await _session.BouncerStateAsync();
        var index = _state.Networks.FindIndex(n => n.Name.Equals(select, StringComparison.OrdinalIgnoreCase));
        if (index < 0 && _state.Networks.Count > 0) index = 0;
        _filling = true;
        _networks.Items.Clear();
        foreach (var network in _state.Networks) _networks.Items.Add(network.Name);
        _networks.SelectedIndex = index;
        _filling = false;

        var chosen = index < 0 ? null : _state.Networks[index];
        if (!keepForm || chosen is null || _network?.Name != chosen.Name) Fill(chosen);
        else
        {
            _network = chosen;
            FillLists();
        }
        await LoadScriptsAsync();
    }

    private void Fill(BouncerNetwork? network)
    {
        _network = network;
        var n = network ?? new() { Nick = _state.Networks.FirstOrDefault()?.Nick ?? _session.Nick };
        _name.Text = n.Name;
        _host.Text = n.Host;
        _port.Text = $"{n.Port}";
        _tls.IsChecked = n.Tls;
        _fallbacks.Text = string.Join('\n', n.Fallbacks.Select(f => $"{f.Host}:{(f.Tls ? "+" : "")}{f.Port}"));
        _nick.Text = n.Nick;
        _realName.Text = n.RealName;
        _account.Text = n.Account;
        _account.PlaceholderText = T("wie der Nick");
        _accountPassword.Password = _serverPassword.Password = "";
        _accountPassword.PlaceholderText = n.HasAccountPassword ? T("gespeichert") : T("keines");
        _serverPassword.PlaceholderText = n.HasServerPassword ? T("gespeichert") : T("keines");
        _dropAccountPassword.IsChecked = _dropServerPassword.IsChecked = false;
        _dropAccountPassword.Visibility = Ui.Show(n.HasAccountPassword);
        _dropServerPassword.Visibility = Ui.Show(n.HasServerPassword);
        _autoOp.Text = string.Join(' ', n.AutoOp);
        _opService.Text = n.OpService;
        _opText.Text = n.OpText;
        _away.SelectedIndex = n.Away is null ? 0 : n.Away.Length > 0 ? 1 : 2;
        _awayText.Text = n.Away ?? "";
        _awayText.Visibility = Ui.Show(_away.SelectedIndex == 1);
        _keepNick.IsChecked = n.KeepNick;
        _addEntry.Visibility = Ui.Show(network is null && _addToClient is not null);
        _reconnect.Visibility = _remove.Visibility = _channelPart.Visibility = _status.Visibility = Ui.Show(network is not null);
        _save.Content = network is null ? T("Netz anlegen") : T("Speichern");
        ShowRole();
        FillLists();
    }

    private bool Restricted => _state.Admin == false;

    /// <summary>Was nur der Admin ändern darf, ist für alle anderen gesperrt.</summary>
    private void ShowRole()
    {
        var choosing = Restricted && _network is null;
        foreach (var field in new Control[] { _name, _host, _port, _tls, _fallbacks }) field.IsEnabled = !Restricted;
        _name.Visibility = Ui.Show(!choosing);
        // Schon gewählte Netze stehen nicht noch einmal zur Wahl.
        _offers = [.. (_state.Available ?? []).Where(o => _state.Networks.All(n => !n.Name.Equals(o.Name, StringComparison.OrdinalIgnoreCase)))];
        _choice.Visibility = Ui.Show(choosing && _offers.Count > 0);
        _roleHint.Text = choosing && _offers.Count == 0 ? T("Es gibt kein weiteres Netz zur Auswahl. Neue Netze legt der Admin des Bouncers an.")
            : Restricted ? T("Server und neue Netze legt der Admin des Bouncers fest.")
            : _state.Admin == true && _network is null ? T("Netze, die du anlegst, stehen allen Nutzern des Bouncers zur Wahl.") : "";
        _roleHint.Visibility = Ui.ShowText(_roleHint.Text);
        _save.IsEnabled = !choosing || _offers.Count > 0;
        if (!choosing) return;
        _choice.Items.Clear();
        foreach (var offer in _offers) _choice.Items.Add(offer.Name);
        _choice.SelectedIndex = _offers.Count > 0 ? 0 : -1;
        ApplyOffer();
    }

    private void ApplyOffer()
    {
        if (_choice.SelectedIndex is var i && (i < 0 || i >= _offers.Count)) return;
        var offer = _offers[_choice.SelectedIndex];
        _name.Text = offer.Name;
        _host.Text = offer.Host;
        _port.Text = $"{offer.Port}";
        _tls.IsChecked = offer.Tls;
        _fallbacks.Text = string.Join('\n', (offer.Fallbacks ?? []).Select(f => $"{f.Host}:{(f.Tls ? "+" : "")}{f.Port}"));
        _opService.Text = offer.OpService;
        _opText.Text = offer.OpText;
    }

    /// <summary>Alles, was nicht zum Formular gehört.</summary>
    private void FillLists()
    {
        var network = _network;
        _status.Text = network is null ? "" : network.Online ? T("Verbunden mit {0}", network.Server) : T("Nicht verbunden");

        _channels.Children.Clear();
        foreach (var channel in network?.Channels ?? [])
        {
            var part = Small(T("Verlassen"));
            part.Click += async (_, _) => await RunAsync(async () =>
            {
                await AskAsync("part", ("network", network!.Name), ("channel", channel.Name));
                await LoadAsync(network.Name, keepForm: true);
            });
            var notes = string.Join(", ", new[] { channel.HasKey ? T("mit Schlüssel") : "", channel.Joined ? "" : T("nicht betreten") }.Where(t => t.Length > 0));
            _channels.Children.Add(Stretched(Line(notes.Length > 0 ? $"{channel.Name}  ({notes})" : channel.Name), part));
        }

        _devices.Children.Clear();
        if (_state.Devices.Count == 0) _devices.Children.Add(Hint(T("Es ist kein Gerät gekoppelt.")));
        foreach (var device in _state.Devices)
        {
            var revoke = Small(T("Sperren"));
            Confirm(revoke, T("{0} sperren und trennen", device.Name), async () =>
            {
                await AskAsync("revoke", ("name", device.Name));
                await LoadAsync(_network?.Name, keepForm: true);
            });
            var text = device.Added.Length >= 10 ? T("{0}, gekoppelt am {1}", device.Name, device.Added[..10]) : device.Name;
            _devices.Children.Add(Stretched(Line(device.Current ? text + T(" (dieses Gerät)") : text), revoke));
        }

        _accept.Children.Clear();
        if (network is not null && network.Accept.Count == 0) _accept.Children.Add(Hint(T("Ohne Gerät wird von niemandem etwas angenommen.")));
        foreach (var mask in network?.Accept ?? [])
        {
            var remove = Small(T("Entfernen"));
            remove.Click += async (_, _) => await RunAsync(async () =>
            {
                await AskAsync("accept", ("network", network!.Name), ("mask", mask), ("add", false));
                await LoadAsync(network.Name, keepForm: true);
            });
            _accept.Children.Add(Stretched(Line(mask), remove));
        }

        _files.Children.Clear();
        if (network is not null && network.Files.Count == 0) _files.Children.Add(Hint(T("Der Eingang ist leer.")));
        foreach (var file in network?.Files ?? [])
            _files.Children.Add(Line(T("{0} von {1}, {2} Bytes", file.Name, file.Sender.Split('!')[0], file.Size)));

        _scripts.Text = network is null ? "" : network.Scripts.Count > 0 ? string.Join('\n', network.Scripts) : T("Keine Skripte geladen.");
        ShowScripts();
    }

    private async Task SaveAsync()
    {
        if (KeepsScript()) return;
        var name = _name.Text.Trim();
        var host = _host.Text.Trim();
        var nick = _nick.Text.Trim();
        if (name.Length == 0 || name.AsSpan().IndexOfAny("/\\:@ ") >= 0) throw new IOException(T("Der Name darf nicht leer sein und weder / \\ : @ noch Leerzeichen enthalten."));
        if (host.Length == 0 || host.Any(char.IsWhiteSpace)) throw new IOException(T("Gib eine Serveradresse ein."));
        if (!int.TryParse(_port.Text.Trim(), out var port) || port is < 1 or > 65535) throw new IOException(T("Der Port muss zwischen 1 und 65535 liegen."));
        if (NetworkSettings.CheckNick(nick) is { } problem) throw new IOException(problem);

        var fallbacks = new List<BouncerEndpoint>();
        foreach (var line in _fallbacks.Text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            // Der letzte Doppelpunkt trennt, damit auch IPv6-Adressen gehen.
            var colon = line.LastIndexOf(':');
            var rest = colon > 0 ? line[(colon + 1)..] : "";
            if (!int.TryParse(rest.TrimStart('+'), out var other) || other is < 1 or > 65535 || line[..colon].Any(char.IsWhiteSpace))
                throw new IOException(T("Ersatzserver stehen als adresse:port da: {0}", line));
            fallbacks.Add(new(line[..colon].Trim('[', ']'), other, rest.StartsWith('+')));
        }

        var isNew = _network is null;
        var form = new Dictionary<string, object?>
        {
            ["host"] = host, ["port"] = port, ["tls"] = _tls.IsChecked == true, ["fallbacks"] = fallbacks,
            ["nick"] = nick, ["realName"] = _realName.Text.Trim(), ["account"] = _account.Text.Trim(),
            ["autoOp"] = _autoOp.Text.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries),
            ["opService"] = _opService.Text.Trim(), ["opText"] = _opText.Text.Trim(),
            ["away"] = _away.SelectedIndex switch { 1 => _awayText.Text.Trim(), 2 => "", _ => null },
            ["keepNick"] = _keepNick.IsChecked == true,
        };
        var request = new Dictionary<string, object?> { ["op"] = isNew ? "addNetwork" : "setNetwork", ["network"] = isNew ? name : _network!.Name };
        // Nur Geändertes senden: Der Nick beim Bouncer kann gerade ein Ersatznick sein, und eine neue Adresse kostet die Passwörter.
        var before = _network is { } old ? Settings(old) : [];
        foreach (var (key, value) in form)
            if (isNew || JsonSerializer.Serialize(value) != JsonSerializer.Serialize(before[key])) request[key] = value;
        // Bei einem gewählten Netz nimmt der Bouncer die Adresse selbst.
        if (isNew && Restricted)
            foreach (var key in new[] { "host", "port", "tls", "fallbacks" }) request.Remove(key);
        if (!isNew && name != _network!.Name) request["newName"] = name;
        var moved = !isNew && new[] { "host", "port", "tls", "fallbacks" }.Any(request.ContainsKey);
        // Ohne Angabe bleibt das gespeicherte Passwort, leer löscht es.
        if (_dropAccountPassword.IsChecked == true) request["accountPassword"] = "";
        else if (_accountPassword.Password.Length > 0) request["accountPassword"] = _accountPassword.Password;
        if (_dropServerPassword.IsChecked == true) request["serverPassword"] = "";
        else if (_serverPassword.Password.Length > 0) request["serverPassword"] = _serverPassword.Password;

        var renamed = request.ContainsKey("newName");
        var lost = moved && (_network!.HasAccountPassword && !request.ContainsKey("accountPassword") || _network.HasServerPassword && !request.ContainsKey("serverPassword"));
        var isFirst = isNew && _state.Networks.Count == 0;
        await _session.AdminAsync(request);
        if (isFirst && _firstNetwork is not null)
        {
            Hide();
            _firstNetwork(name, nick);
            return;
        }
        var addEntry = isNew && _addToClient is not null && _addEntry.IsChecked == true;
        if (addEntry) _addToClient!(name, nick);
        if (renamed && Moved(_network!.Name, name)) return;
        await LoadAsync(name);
        var saved = renamed && _moveInClient is null ? T("Gespeichert. Ändere im Client auch den Kontonamen dieses Netzes, er enthält den alten Namen.")
            : isNew && !addEntry ? T("Angelegt. Lege im Client ein Netz mit dem Konto nutzer/{0} an.", name) : T("Gespeichert.");
        Done(lost ? saved + " " + T("Weil sich die Serveradresse geändert hat, hat der Bouncer die gespeicherten Passwörter gelöscht. Trag sie neu ein.") : saved);
    }

    /// <returns>Ob sich der Dialog geschlossen hat, weil seine eigene Verbindung betroffen ist.</returns>
    private bool Moved(string name, string? newName)
    {
        var isOwn = name.Equals(_own, StringComparison.OrdinalIgnoreCase);
        // Erst schließen, damit das neue Verbinden fragen kann.
        if (isOwn) Hide();
        _moveInClient?.Invoke(name, newName);
        return isOwn;
    }

    /// <summary>Die Felder des Formulars, wie sie beim Laden waren.</summary>
    private static Dictionary<string, object?> Settings(BouncerNetwork n) => new()
    {
        ["host"] = n.Host, ["port"] = n.Port, ["tls"] = n.Tls, ["fallbacks"] = n.Fallbacks,
        ["nick"] = n.Nick, ["realName"] = n.RealName, ["account"] = n.Account,
        ["autoOp"] = n.AutoOp, ["opService"] = n.OpService, ["opText"] = n.OpText, ["away"] = n.Away, ["keepNick"] = n.KeepNick,
    };

    private Task<JsonElement> AskAsync(string op, params (string Key, object? Value)[] fields)
    {
        var request = new Dictionary<string, object?> { ["op"] = op };
        foreach (var (key, value) in fields) request[key] = value;
        return _session.AdminAsync(request);
    }

    /// <summary>Nur eine Aktion zur Zeit, Fehler erscheinen oben.</summary>
    private async Task RunAsync(Func<Task> action)
    {
        if (_busy) return;
        _busy = true;
        _error.Visibility = _done.Visibility = Visibility.Collapsed;
        _scroller.IsEnabled = _picker.IsHitTestVisible = false;
        try { await action(); }
        catch (IOException ex)
        {
            ShowError(ex.Message);
        }
        finally
        {
            _busy = false;
            _scroller.IsEnabled = _picker.IsHitTestVisible = true;
        }
    }

    private void ShowError(string text)
    {
        _done.Visibility = Visibility.Collapsed;
        _error.Text = text;
        _error.Visibility = Visibility.Visible;
    }

    /// <summary>Ob ein ungespeichertes Skript verloren ginge, dann gibt es einen Hinweis.</summary>
    private bool KeepsScript()
    {
        if (!ScriptDirty) return false;
        ShowError(T("Bitte erst das Skript speichern. Mit \"Schließen\" verwirfst du die Änderungen."));
        return true;
    }

    private void Done(string text)
    {
        _done.Text = text;
        _done.Visibility = Visibility.Visible;
    }

    /// <summary>Erst ein zweiter Klick führt die Aktion aus.</summary>
    private void Confirm(Button button, string question, Func<Task> action)
    {
        var yes = new Button { Content = question };
        var flyout = new Flyout { Content = yes };
        button.Flyout = flyout;
        yes.Click += async (_, _) =>
        {
            flyout.Hide();
            await RunAsync(action);
        };
    }

    private static TextBox Field(string header, string placeholder = "") => new() { Header = header, PlaceholderText = placeholder };

    private static TextBlock Hint(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Opacity = 0.7, FontSize = 12 };

    private static TextBlock Line(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };

    private static Button Small(string text) => new() { Content = text, Padding = new(8, 2, 8, 3), FontSize = 12 };

    private static Grid Columns(params FrameworkElement[] children)
    {
        var grid = new Grid { ColumnSpacing = 8 };
        foreach (var child in children)
        {
            grid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            child.HorizontalAlignment = HorizontalAlignment.Stretch;
            child.VerticalAlignment = VerticalAlignment.Bottom;
            Grid.SetColumn(child, grid.Children.Count);
            grid.Children.Add(child);
        }
        return grid;
    }

    /// <summary>Links, was Platz braucht, rechts ein Knopf.</summary>
    private static Grid Stretched(FrameworkElement main, FrameworkElement button)
    {
        var grid = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new() { Width = new(1, GridUnitType.Star) }, new() { Width = GridLength.Auto } } };
        Grid.SetColumn(button, 1);
        button.VerticalAlignment = VerticalAlignment.Bottom;
        grid.Children.Add(main);
        grid.Children.Add(button);
        return grid;
    }
}

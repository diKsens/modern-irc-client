namespace IrcClient;

/// <summary>Führt beim ersten Start zu einem Netz und den ersten Channels.</summary>
public sealed class WelcomeDialog : ContentDialog
{
    /// <summary>Bekannte Channels zum Ausprobieren. Wo keiner geprüft ist, hilft die Channelliste.</summary>
    private static readonly (string Host, string Description, string[] Channels)[] Suggestions =
    [
        ("irc.libera.chat", T("Freie Software und Technik, das größte Netz, meist englisch"), ["#libera", "#linux", "#python", "#archlinux", "##chat"]),
        ("irc.hackint.org", T("Hackerspaces und Chaos Computer Club, viel auf Deutsch"), ["#hackint"]),
        ("irc.oftc.net", T("Freie Software, Heimat von Debian, meist englisch"), ["#debian", "#oftc"]),
        ("irc.rizon.net", T("Anime, Spiele und Gemischtes, meist englisch"), []),
    ];

    private readonly AppSettings _settings;
    private readonly List<NetworkSettings> _networks;
    private readonly TextBox _nick = new() { Header = T("Dein Nick, also dein Name im Chat"), PlaceholderText = T("z. B. maria_k"), MaxLength = 30 };
    private readonly ComboBox _network = new() { Header = T("Netz"), HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _description = Hint("");
    private readonly StackPanel _channels = new() { Spacing = 2 };
    private readonly CheckBox _autoConnect = new() { Content = T("Beim Start automatisch verbinden"), IsChecked = true };
    private readonly TextBlock _error = Hint("");

    public WelcomeDialog(AppSettings settings)
    {
        _settings = settings;
        _networks = [.. settings.Networks.Where(n => Suggestions.Any(s => s.Host == n.Host))];
        Title = T("Willkommen");
        PrimaryButtonText = T("Loslegen");
        SecondaryButtonText = T("Selbst einrichten");
        DefaultButton = ContentDialogButton.Primary;

        _network.ItemsSource = _networks.Select(n => n.Name).ToList();
        _network.SelectionChanged += (_, _) => ShowNetwork();
        _network.SelectedIndex = _networks.Count > 0 ? 0 : -1;
        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Spacing = 12, Padding = new(0, 0, 12, 0), MaxWidth = 760,
                Children =
                {
                    new TextBlock { Text = T("IRC besteht aus Netzen, und in jedem gibt es Channels zu vielen Themen. Ein Konto brauchst du nicht."), TextWrapping = TextWrapping.Wrap },
                    Sections.Card("", _nick, _error,
                        Hint(T("Was du in Channels schreibst, können alle dort lesen. Viele Netze zeigen anderen auch deine IP-Adresse oder deinen Anbieter."))),
                    Sections.Card("", _network, _description, _channels, _autoConnect),
                },
            },
        };
        _error.Visibility = Visibility.Collapsed;
        PrimaryButtonClick += OnStart;
        SecondaryButtonClick += (_, _) => WantsDetails = true;
        Opened += (_, _) => _nick.Focus(FocusState.Programmatic);
    }

    /// <summary>Das gewählte Netz, sonst null.</summary>
    public NetworkSettings? Result { get; private set; }
    /// <summary>Der Nutzer kennt sich aus und möchte alle Angaben selbst machen.</summary>
    public bool WantsDetails { get; private set; }

    private void ShowNetwork()
    {
        if (_network.SelectedIndex < 0) return;
        var (_, description, channels) = Suggestions.First(s => s.Host == _networks[_network.SelectedIndex].Host);
        _description.Text = description;
        _channels.Children.Clear();
        _channels.Children.Add(new TextBlock { Text = channels.Length > 0 ? T("Channels zum Reinschauen") : T("Channels") });
        foreach (var channel in channels) _channels.Children.Add(new CheckBox { Content = channel, IsChecked = channel == channels[0] });
        _channels.Children.Add(Hint(T("Wählst du keinen, zeigt dir der Client nach dem Verbinden die Liste aller Channels.")));
    }

    private void OnStart(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        if (_network.SelectedIndex < 0) return;
        var nick = _nick.Text.Trim();
        if (NetworkSettings.CheckNick(nick) is { } error)
        {
            _error.Text = error;
            _error.Visibility = Visibility.Visible;
            args.Cancel = true;
            return;
        }
        foreach (var known in _settings.Networks) known.Nick = nick;
        var network = _networks[_network.SelectedIndex];
        network.Channels = string.Join(", ", _channels.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => c.Content));
        network.AutoConnect = _autoConnect.IsChecked == true;
        _settings.Save();
        Result = network;
    }

    private static TextBlock Hint(string text) => new() { Text = text, FontSize = 12, Opacity = 0.75, TextWrapping = TextWrapping.Wrap };
}

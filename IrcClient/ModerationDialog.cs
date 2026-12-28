using System.Globalization;
using Microsoft.UI.Xaml.Automation;

namespace IrcClient;

/// <summary>Topic, Modi, Bannliste und automatischer Schutz eines Channels.</summary>
public sealed class ModerationDialog : ContentDialog, IPagedDialog
{
    private readonly SelectorBar _tabs = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private readonly List<StackPanel> _pages = [];
    private readonly ScrollViewer _scroller = new();
    private static readonly (char Mode, string Text)[] Flags =
    [
        ('t', T("Nur Operatoren ändern das Topic")), ('n', T("Keine Nachrichten von außerhalb")), ('m', T("Moderiert, nur mit Voice schreiben")),
        ('i', T("Nur für Eingeladene")), ('s', T("Geheim, nicht in der Channelliste")),
    ];

    private readonly Conversation _channel;
    private readonly ChannelModes _modes;
    private readonly bool _isOperator;
    private readonly Dictionary<char, CheckBox> _flags = [];
    private readonly TextBox _topic = new() { PlaceholderText = T("kein Topic"), TextWrapping = TextWrapping.Wrap, MaxHeight = 110 };
    private readonly string _oldTopic;
    private readonly TextBox _key = new() { Header = T("Schlüssel"), PlaceholderText = T("keiner") };
    private readonly TextBox _limit = new() { Header = T("Höchstzahl Nutzer"), PlaceholderText = T("keine") };
    private readonly StackPanel _bans = new() { Spacing = 2 };
    private readonly TextBox _newBan = new() { PlaceholderText = T("Nick oder Maske, z. B. *!*@host") };
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Foreground = Ui.AlertBrush };
    private readonly CheckBox _flood = new() { Content = T("Wer zu schnell schreibt, fliegt raus") };
    private readonly TextBox _floodLines = Number(), _floodSeconds = Number(), _banMinutes = Number(), _joins = Number(), _joinSeconds = Number(), _lockMinutes = Number();
    private readonly CheckBox _floodBan = new() { Content = T("Dazu Bann, Minuten:"), MinWidth = 0 };
    private readonly CheckBox _waves = new() { Content = T("Bei Join-Wellen vorübergehend schließen") };

    public ModerationDialog(Conversation channel, ChannelGuard guard)
    {
        _channel = channel;
        _isOperator = channel.Session.IsOperator(channel);
        _modes = ChannelModes.Parse(channel.Modes, channel.Session.Features);
        Title = T("{0} verwalten", channel.Name);
        PrimaryButtonText = T("Übernehmen");
        SecondaryButtonText = channel.Session.IsQuakeNet ? T("Q …") : T("ChanServ …");
        SecondaryButtonClick += (_, _) => WantsServices = true;
        CloseButtonText = T("Schließen");
        DefaultButton = ContentDialogButton.None; // Enter soll im Bannfeld nichts anderes auslösen.

        var head = new StackPanel { Spacing = 8, MaxWidth = 760, Children = { _tabs } };
        if (!_isOperator) head.Children.Add(Hint(T("Du bist hier kein Operator. Modi und Banns kannst du deshalb nur ansehen.")));
        head.Children.Add(_error);
        var body = new StackPanel { Padding = new(0, 0, 12, 0), MaxWidth = 760 };
        var page = Page(T("Topic und Modi"));

        // Formatcodes stehen wie im Eingabefeld als Symbole da und bleiben so erhalten.
        _oldTopic = IrcText.ToInput(channel.Topic);
        var mayTopic = channel.Session.CanSetTopic(channel);
        if (channel.Session.Features.TopicLength is > 0 and var length) _topic.MaxLength = Math.Max(length, _oldTopic.Length);
        _topic.Text = _oldTopic;
        _topic.IsReadOnly = !mayTopic;
        AutomationProperties.SetName(_topic, "Topic");
        var panel = Section("Topic");
        panel.Children.Add(_topic);
        if (!mayTopic) panel.Children.Add(Hint(T("Hier dürfen nur Operatoren das Topic ändern.")));

        panel = Section(T("Modi"));
        foreach (var (mode, text) in Flags.Where(f => channel.Session.Features.HasChannelMode(f.Mode)))
        {
            var box = new CheckBox { Content = $"{text} (+{mode})", IsChecked = _modes.Flags.Contains(mode), IsEnabled = _isOperator };
            _flags[mode] = box;
            panel.Children.Add(box);
        }
        _key.Text = _modes.Key;
        _limit.Text = _modes.Limit > 0 ? _modes.Limit.ToString() : "";
        _key.IsEnabled = _limit.IsEnabled = _newBan.IsEnabled = _isOperator;
        panel.Children.Add(Columns(_key, _limit));

        page = Page(T("Bannliste"));
        panel = Section(T("Bannliste"));
        panel.Children.Add(new ScrollViewer { Content = _bans, MaxHeight = 280 });
        var add = new Button { Content = T("Bannen"), IsEnabled = _isOperator };
        add.Click += OnBan;
        panel.Children.Add(new Grid
        {
            ColumnSpacing = 8, ColumnDefinitions = { new() { Width = new(1, GridUnitType.Star) }, new() { Width = GridLength.Auto } },
            Children = { _newBan, add },
        });
        Grid.SetColumn(add, 1);

        page = Page(T("Schutz"));
        panel = Section(T("Automatischer Schutz"));
        panel.Children.Add(Hint(T("Läuft nur, solange der Client offen ist und du hier Operator bist. Wer selbst Op oder Voice hat, ist ausgenommen.")));
        _flood.IsChecked = guard.StopsFlood;
        _floodBan.IsChecked = guard.BansFlooders;
        _waves.IsChecked = guard.StopsJoinWaves;
        (_floodLines.Text, _floodSeconds.Text, _banMinutes.Text) = ($"{guard.FloodLines}", $"{guard.FloodSeconds}", $"{guard.BanMinutes}");
        (_joins.Text, _joinSeconds.Text, _lockMinutes.Text) = ($"{guard.Joins}", $"{guard.JoinSeconds}", $"{guard.LockMinutes}");
        panel.Children.Add(_flood);
        panel.Children.Add(Row(T("ab"), _floodLines, T("Zeilen in"), _floodSeconds, T("Sekunden")));
        panel.Children.Add(Row(_floodBan, _banMinutes));
        panel.Children.Add(_waves);
        panel.Children.Add(Row(T("ab"), _joins, T("Beitritten in"), _joinSeconds, T("Sekunden, für"), _lockMinutes, T("Minuten")));

        _scroller.Content = body;
        var layout = new Grid { RowSpacing = 8, RowDefinitions = { new() { Height = GridLength.Auto }, new() { Height = new(1, GridUnitType.Star) } }, Children = { head, _scroller } };
        Grid.SetRow(_scroller, 1);
        Content = layout;
        _tabs.SelectionChanged += (_, _) => ShowPage();
        _tabs.SelectedItem = _tabs.Items[0];
        PrimaryButtonClick += OnApply;
        Opened += (_, _) => LoadBans();

        StackPanel Section(string title)
        {
            var card = Sections.Card(title);
            page.Children.Add(card);
            return (StackPanel)card.Child;
        }

        StackPanel Page(string title)
        {
            var panel = new StackPanel { Spacing = 12, Visibility = Visibility.Collapsed };
            _tabs.Items.Add(new SelectorBarItem { Text = title });
            _pages.Add(panel);
            body.Children.Add(panel);
            return panel;
        }
    }

    public IReadOnlyList<FrameworkElement> PageList => _pages;

    public event Action? PagesChanged;

    private void ShowPage()
    {
        var selected = _tabs.Items.IndexOf(_tabs.SelectedItem);
        for (var i = 0; i < _pages.Count; i++) _pages[i].Visibility = Ui.Show(i == selected);
        _scroller.ChangeView(null, 0, null, true);
    }

    /// <summary>Der Nutzer will zu den Diensten des Netzes, etwa um Op zu holen.</summary>
    public bool WantsServices { get; private set; }

    /// <summary>Der neue Schutz, null beim Abbrechen.</summary>
    public ChannelGuard? Guard { get; private set; }

    private async void LoadBans()
    {
        _bans.Children.Clear();
        _bans.Children.Add(Hint(T("Wird geladen …")));
        try
        {
            var bans = await _channel.Session.LoadBansAsync(_channel);
            _bans.Children.Clear();
            if (bans.Count == 0) _bans.Children.Add(Hint(T("Niemand ist gebannt.")));
            foreach (var ban in bans) _bans.Children.Add(BanRow(ban));
            PagesChanged?.Invoke();
        }
        catch (IOException ex)
        {
            _bans.Children.Clear();
            _bans.Children.Add(Hint(T("Die Bannliste ist nicht verfügbar: {0}", ex.Message)));
        }
    }

    private Grid BanRow(BanEntry ban)
    {
        var details = string.Join(", ", new[] { ban.By.Length > 0 ? T("von {0}", ban.By) : "", ban.Since?.ToString(T("d. MMM yyyy"), Texts.Culture) ?? "" }.Where(d => d.Length > 0));
        var remove = new Button { Content = T("Aufheben"), IsEnabled = _isOperator, Padding = new(8, 2, 8, 3), FontSize = 12 };
        remove.Click += async (_, _) => await TryAsync(async () =>
        {
            remove.IsEnabled = false;
            await _channel.Session.UnbanAsync(_channel, ban.Mask);
            LoadBans();
        });
        Grid.SetColumn(remove, 1);
        return new Grid
        {
            ColumnSpacing = 8, Margin = new(0, 0, 12, 0), ColumnDefinitions = { new() { Width = new(1, GridUnitType.Star) }, new() { Width = GridLength.Auto } },
            Children = { new StackPanel { Children = { new TextBlock { Text = ban.Mask, TextTrimming = TextTrimming.CharacterEllipsis }, Hint(details) } }, remove },
        };
    }

    private async void OnBan(object sender, RoutedEventArgs e)
    {
        var mask = _newBan.Text.Trim();
        if (mask.Length == 0) return;
        await TryAsync(async () =>
        {
            await _channel.Session.BanAsync(_channel, mask);
            _newBan.Text = "";
            LoadBans();
        });
    }

    private async void OnApply(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var limit = 0;
        var numbers = new[] { (_floodLines, 2, 100), (_floodSeconds, 1, 300), (_banMinutes, 1, 1440), (_joins, 2, 500), (_joinSeconds, 1, 300), (_lockMinutes, 1, 1440) };
        var isModeWrong = _limit.Text.Trim().Length > 0 && !(int.TryParse(_limit.Text.Trim(), out var given) && given > 0)
            || _key.Text.Trim().Any(c => char.IsWhiteSpace(c) || c == ',');
        var error = _limit.Text.Trim().Length > 0 && !(int.TryParse(_limit.Text.Trim(), out limit) && limit > 0) ? T("Die Höchstzahl muss eine Zahl über 0 sein.")
            : _key.Text.Trim().Any(c => char.IsWhiteSpace(c) || c == ',') ? T("Der Schlüssel darf weder Leerzeichen noch Kommas enthalten.")
            : numbers.Any(n => !int.TryParse(n.Item1.Text.Trim(), out var value) || value < n.Item2 || value > n.Item3) ? T("Beim Schutz fehlt eine Zahl, oder sie ist zu groß oder zu klein.")
            : null;
        if (error is not null)
        {
            // Zum Reiter mit der falschen Eingabe: Schlüssel und Höchstzahl stehen im ersten, die Zahlen des Schutzes im letzten.
            _tabs.SelectedItem = _tabs.Items[isModeWrong ? 0 : 2];
            ShowError(error);
            args.Cancel = true;
            return;
        }

        Guard = new()
        {
            StopsFlood = _flood.IsChecked == true, FloodLines = Value(_floodLines), FloodSeconds = Value(_floodSeconds),
            BansFlooders = _floodBan.IsChecked == true, BanMinutes = Value(_banMinutes),
            StopsJoinWaves = _waves.IsChecked == true, Joins = Value(_joins), JoinSeconds = Value(_joinSeconds), LockMinutes = Value(_lockMinutes),
        };
        // Nur eine eigene Änderung senden, damit ein inzwischen neues Topic stehen bleibt.
        if (!_topic.IsReadOnly && _topic.Text != _oldTopic)
        {
            try { await _channel.Session.SetTopicAsync(_channel, IrcText.FromInput(_topic.Text)); }
            catch (IOException ex) { _channel.AddError(T("Das Topic wurde nicht geändert: {0}", ex.Message)); }
        }
        if (!_isOperator) return;

        // Modi, die der Dialog nicht kennt, bleiben unangetastet.
        var flags = _modes.Flags.Where(f => !_flags.ContainsKey(f)).Concat(_flags.Where(f => f.Value.IsChecked == true).Select(f => f.Key)).ToHashSet();
        try { await _channel.Session.ChangeModesAsync(_channel, _modes.ChangesTo(new(flags, _key.Text.Trim(), limit))); }
        catch (IOException ex) { _channel.AddError(T("Die Modi wurden nicht geändert: {0}", ex.Message)); }

        static int Value(TextBox box) => int.Parse(box.Text.Trim());
    }

    private async Task TryAsync(Func<Task> action)
    {
        try
        {
            _error.Visibility = Visibility.Collapsed;
            await action();
        }
        catch (IOException ex) { ShowError(ex.Message); }
    }

    private void ShowError(string text)
    {
        _error.Text = text;
        _error.Visibility = Visibility.Visible;
        _error.StartBringIntoView();
    }

    private static TextBox Number() => new() { Width = 56, MinWidth = 0, MaxLength = 4 };

    private static TextBlock Hint(string text) => new() { Text = text, FontSize = 12, Opacity = 0.75, TextWrapping = TextWrapping.Wrap };

    private static Grid Columns(FrameworkElement left, FrameworkElement right)
    {
        Grid.SetColumn(right, 1);
        return new Grid { ColumnSpacing = 10, ColumnDefinitions = { new() { Width = new(1, GridUnitType.Star) }, new() { Width = new(1, GridUnitType.Star) } }, Children = { left, right } };
    }

    private static StackPanel Row(params object[] parts)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new(28, 0, 0, 0) };
        foreach (var part in parts) row.Children.Add(part as UIElement ?? new TextBlock { Text = (string)part, VerticalAlignment = VerticalAlignment.Center });
        return row;
    }
}

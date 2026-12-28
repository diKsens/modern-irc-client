using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace IrcClient;

/// <summary>
/// NickServ und ChanServ oder Q als Fenster. Jeder Knopf schickt genau einen Befehl, die Antworten stehen darunter.
/// Von selbst wird nichts gesendet, damit die Anmeldung und das Auto-OP eines Bouncers ungestört bleiben.
/// </summary>
public sealed class ServicesDialog : ContentDialog, ITallDialog
{
    private const int ButtonsPerRow = 3;
    private const int MaxReplyLength = 20_000;

    private readonly IrcSession _session;
    /// <summary>Trägt ein neues Kontopasswort im Client ein und sagt, was geschehen ist.</summary>
    private readonly Func<string, Task<string>> _rememberPassword;
    private readonly IReadOnlyList<ServicePage> _pages;
    private readonly List<StackPanel> _panels = [];
    private readonly SelectorBar _tabs = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private readonly ScrollViewer _scroller = new();
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Foreground = Ui.AlertBrush };
    private readonly TextBlock _done = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private readonly TextBox _replies = new()
    {
        IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 110, FontSize = 12,
        FontFamily = new FontFamily(OperatingSystem.IsWindows() ? "Consolas" : "monospace"),
        PlaceholderText = T("Hier erscheinen die Antworten."),
    };
    private readonly TextBox _own = new() { PlaceholderText = T("Eigener Befehl, z. B. HELP") };
    /// <summary>Erscheint erst nach einer Passwortänderung.</summary>
    private readonly Button _remember = new() { Content = T("Hat geklappt: neues Passwort im Client merken"), Visibility = Visibility.Collapsed };
    private string _newPassword = "";
    private readonly Grid _body;

    /// <param name="startWith">Mit Channel beginnt das Fenster auf dessen Seite.</param>
    public ServicesDialog(IrcSession session, string? startWith, string channel, Func<string, Task<string>> rememberPassword)
    {
        _session = session;
        _rememberPassword = rememberPassword;
        _pages = session.ServicePages();
        Title = session.IsQuakeNet ? T("Konto und Channels bei Q") : T("NickServ und ChanServ");
        CloseButtonText = T("Schließen");

        foreach (var page in _pages)
        {
            _tabs.Items.Add(new SelectorBarItem { Text = page.Title });
            _panels.Add(Build(page, channel));
        }
        _tabs.SelectionChanged += (_, _) => ShowPage();

        var send = Sections.Button("\uE724", T("Senden"));
        send.Click += async (_, _) => await SendOwnAsync();
        _own.KeyDown += async (_, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Enter) return;
            e.Handled = true;
            await SendOwnAsync();
        };
        AutomationProperties.SetName(_replies, T("Antworten"));
        AutomationProperties.SetName(_own, T("Eigener Befehl"));
        _remember.Click += async (_, _) =>
        {
            _remember.Visibility = Visibility.Collapsed;
            Show(_done, await _rememberPassword(_newPassword));
            _newPassword = "";
        };

        var note = new StackPanel { Spacing = 4, MaxWidth = 760 };
        if (!session.IsQuakeNet && session.Features.Network is not ("Libera.Chat" or "Libera"))
            note.Children.Add(Hint(T("Die Befehle entsprechen denen von Libera.Chat. Andere Netze weichen teils ab, die Antwort sagt dann, wie es dort geht.")));
        if (!session.OwnsAccountPassword)
            note.Children.Add(Hint(T("Der Bouncer meldet sich mit seinen eigenen Angaben an. Änderst du das Passwort, trag es auch beim Bouncer ein.")));

        _scroller.Content = new StackPanel { Padding = new(0, 0, 14, 0), MaxWidth = 760 };
        foreach (var panel in _panels) ((StackPanel)_scroller.Content).Children.Add(panel);

        var own = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new() { Width = new(1, GridUnitType.Star) }, new() { Width = GridLength.Auto } }, Children = { _own, send } };
        Grid.SetColumn(send, 1);
        var foot = new StackPanel { Spacing = 6, MaxWidth = 760, Children = { _error, _done, _remember, Sections.Card(T("Antworten"), _replies, own) } };
        _body = new Grid
        {
            RowSpacing = 8,
            RowDefinitions = { new() { Height = GridLength.Auto }, new() { Height = GridLength.Auto }, new() { Height = new(1, GridUnitType.Star) }, new() { Height = GridLength.Auto } },
            Children = { _tabs, note, _scroller, foot },
        };
        Grid.SetRow(note, 1);
        Grid.SetRow(_scroller, 2);
        Grid.SetRow(foot, 3);
        Content = _body;

        var first = startWith is null ? 0 : _pages.ToList().FindIndex(p => p.IsChannelPage);
        _tabs.SelectedItem = _tabs.Items[Math.Max(0, first)];

        Opened += (_, _) => _session.ServiceReplied += OnReply;
        Closed += (_, _) => _session.ServiceReplied -= OnReply;
    }

    private StackPanel Build(ServicePage page, string channel)
    {
        var panel = new StackPanel { Spacing = 12, Visibility = Visibility.Collapsed };
        var shared = page.Shared.ToDictionary(f => f.Key, f => Input(f, channel));
        if (shared.Count > 0) panel.Children.Add(Sections.Card("", Columns(shared.Values)));

        foreach (var group in page.Groups)
        {
            var inputs = group.Fields.ToDictionary(f => f.Key, f => Input(f, channel));
            var card = Sections.Card(group.Title);
            var section = (StackPanel)card.Child;
            panel.Children.Add(card);
            if (group.Hint.Length > 0) section.Children.Add(Hint(group.Hint));
            foreach (var row in inputs.Values.Chunk(ButtonsPerRow)) section.Children.Add(Columns(row));

            var fields = page.Shared.Concat(group.Fields).ToList();
            var all = shared.Concat(inputs).ToDictionary();
            var buttons = group.Actions.Select(action => (FrameworkElement)ActionButton(page, action, fields, all)).ToList();
            // Gleich breit über den ganzen Abschnitt, ein einzelner Knopf bleibt so breit wie er ist.
            var actions = Sections.Buttons([.. buttons]);
            actions.Fill = buttons.Count > 1;
            actions.Margin = new(0, 4, 0, 0);
            section.Children.Add(actions);
        }
        return panel;
    }

    private FrameworkElement Input(ServiceField field, string channel)
    {
        if (field.Choices.Count > 0)
        {
            var choice = new ComboBox { Header = field.Label, HorizontalAlignment = HorizontalAlignment.Stretch };
            foreach (var (label, value) in field.Choices) choice.Items.Add(new ComboBoxItem { Content = $"{label} ({value})", Tag = value });
            choice.SelectedIndex = 0;
            return choice;
        }
        if (field.IsSecret) return new PasswordBox { Header = field.Label };
        return new TextBox
        {
            Header = field.Label, PlaceholderText = field.Placeholder,
            Text = field.Key switch { ServiceCatalog.Channel => channel, "account" or "nick" => _session.ServiceAccount, _ => "" },
        };
    }

    private static string Read(FrameworkElement input) => input switch
    {
        PasswordBox secret => secret.Password,
        TextBox text => text.Text,
        ComboBox { SelectedItem: ComboBoxItem { Tag: string value } } => value,
        _ => "",
    };

    private Button ActionButton(ServicePage page, ServiceAction action, List<ServiceField> fields, Dictionary<string, FrameworkElement> inputs)
    {
        var button = new Button
        {
            Content = new TextBlock { Text = action.Label, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center },
        };
        AutomationProperties.SetName(button, action.Label);
        button.Click += async (_, _) =>
        {
            _error.Visibility = _done.Visibility = Visibility.Collapsed;
            string command;
            try { command = ServiceCatalog.Build(action.Command, fields, key => Read(inputs[key])); }
            catch (ArgumentException ex)
            {
                Show(_error, ex.Message);
                return;
            }

            if (action.Confirm.Length == 0)
            {
                await SendAsync(page, action, fields, inputs, command);
                return;
            }
            var question = fields.Aggregate(action.Confirm, (text, f) => f.IsSecret ? text : text.Replace($"{{{f.Key}}}", Read(inputs[f.Key]).Trim()));
            var yes = new Button { Content = action.Label };
            var flyout = new Flyout { Content = new StackPanel { Spacing = 8, MaxWidth = 320, Children = { new TextBlock { Text = question, TextWrapping = TextWrapping.Wrap }, yes } } };
            yes.Click += async (_, _) =>
            {
                flyout.Hide();
                await SendAsync(page, action, fields, inputs, command);
            };
            flyout.ShowAt(button);
        };
        return button;
    }

    private async Task SendAsync(ServicePage page, ServiceAction action, List<ServiceField> fields, Dictionary<string, FrameworkElement> inputs, string command)
    {
        var secrets = fields.Where(f => f.IsSecret && action.Command.Contains($"{{{f.Key}")).Select(f => Read(inputs[f.Key])).Where(s => s.Length > 0).ToList();
        var shown = ServiceCatalog.Build(action.Command, fields, key => fields.First(f => f.Key == key).IsSecret && Read(inputs[key]).Length > 0 ? "••••" : Read(inputs[key]));
        var newPassword = action.NewPassword.Length > 0 ? Read(inputs[action.NewPassword]) : "";
        if (!await TrySendAsync(page.Service, page.Target, command, shown, secrets)) return;

        foreach (var input in inputs.Values.OfType<PasswordBox>()) input.Password = "";
        if (newPassword.Length == 0 || !_session.OwnsAccountPassword) return;
        _newPassword = newPassword;
        _remember.Visibility = Visibility.Visible;
    }

    private async Task SendOwnAsync()
    {
        var command = _own.Text.Trim();
        if (command.Length == 0) return;
        _error.Visibility = _done.Visibility = Visibility.Collapsed;
        var page = _pages[Math.Max(0, _tabs.Items.IndexOf(_tabs.SelectedItem))];
        // Hinter dem ersten Wort kann ein Passwort stehen.
        var first = command.Split(' ', 2);
        if (await TrySendAsync(page.Service, page.Target, command, first.Length > 1 ? $"{first[0]} …" : command, [])) _own.Text = "";
    }

    private async Task<bool> TrySendAsync(string service, string target, string command, string shown, List<string> secrets)
    {
        try
        {
            Append($"› {service} {shown}");
            await _session.AskServiceAsync(target, command, secrets);
            return true;
        }
        catch (IOException ex)
        {
            Show(_error, ex.Message);
            return false;
        }
    }

    private void OnReply(string service, string text) => Append($"{service}: {text}");

    private void Append(string line)
    {
        var text = _replies.Text.Length > 0 ? $"{_replies.Text}\n{line}" : line;
        if (text.Length > MaxReplyLength) text = text[^MaxReplyLength..];
        _replies.Text = text;
        _replies.Select(_replies.Text.Length, 0);
    }

    private void ShowPage()
    {
        var selected = _tabs.Items.IndexOf(_tabs.SelectedItem);
        for (var i = 0; i < _panels.Count; i++) _panels[i].Visibility = Ui.Show(i == selected);
        _scroller.ChangeView(null, 0, null, true);
    }

    private static void Show(TextBlock block, string text)
    {
        block.Text = text;
        block.Visibility = Ui.Show(text.Length > 0);
    }

    private static TextBlock Hint(string text) => new() { Text = text, FontSize = 12, Opacity = 0.75, TextWrapping = TextWrapping.Wrap };

    /// <summary>Gleich breite Spalten, auch eine halb gefüllte Reihe.</summary>
    private static Grid Columns(IEnumerable<FrameworkElement> children)
    {
        var grid = new Grid { ColumnSpacing = 8 };
        foreach (var child in children)
        {
            child.HorizontalAlignment = HorizontalAlignment.Stretch;
            child.VerticalAlignment = VerticalAlignment.Bottom;
            Grid.SetColumn(child, grid.Children.Count);
            grid.Children.Add(child);
        }
        while (grid.ColumnDefinitions.Count < Math.Max(ButtonsPerRow, grid.Children.Count)) grid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        return grid;
    }
}

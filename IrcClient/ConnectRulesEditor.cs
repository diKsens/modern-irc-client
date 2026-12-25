using Microsoft.UI.Xaml.Controls.Primitives;

namespace IrcClient;

/// <summary>Die Regeln eines Netzes: Dienste und Befehle, die nach dem Verbinden an die Reihe kommen.</summary>
public sealed class ConnectRulesEditor : UserControl
{
    private readonly StackPanel _rows = new() { Spacing = 4 };
    private readonly MenuFlyout _menu = new();
    private IReadOnlyList<ConnectRule> _others = [];

    public ConnectRulesEditor()
    {
        _menu.Opening += (_, _) => FillMenu();
        Content = new StackPanel
        {
            Spacing = 6,
            Children =
            {
                new TextBlock { Text = T("Nach dem Verbinden") },
                _rows,
                new DropDownButton { Content = T("Hinzufügen"), Flyout = _menu },
            },
        };
        FillMenu();
    }

    /// <param name="others">Regeln anderer Netze, die sich übernehmen lassen.</param>
    public void Load(IReadOnlyList<ConnectRule> rules, IEnumerable<ConnectRule> others)
    {
        _others = [.. others.Except(ConnectRule.Templates).DistinctBy(r => (r.Name, r.Target, r.Text))];
        _rows.Children.Clear();
        foreach (var rule in rules) _rows.Children.Add(new Row(this, rule));
    }

    public List<ConnectRule> Rules => [.. _rows.Children.OfType<Row>().Select(r => r.Rule)];

    /// <summary>Klappt Regeln auf, die so nicht gehen, und nennt dort den Grund.</summary>
    public void ShowInvalid()
    {
        var invalid = _rows.Children.OfType<Row>().Where(r => r.ShowError()).ToList();
        if (invalid.Count > 0) invalid[0].Expand();
    }

    private void FillMenu()
    {
        _menu.Items.Clear();
        foreach (var template in ConnectRule.Templates) Ui.AddItem(_menu, template.Name, () => Add(template, expand: false));
        _menu.Items.Add(new MenuFlyoutSeparator());
        Ui.AddItem(_menu, T("Eigener Dienst"), () => Add(new() { Name = T("Mein Dienst"), Text = T("LOGIN $konto $passwort") }, expand: true));
        Ui.AddItem(_menu, T("Eigener Befehl"), () => Add(new() { Name = T("Mein Befehl"), Text = T("/mode $me +i") }, expand: true));
        if (_others.Count == 0) return;
        var copies = new MenuFlyoutSubItem { Text = T("Aus anderen Netzen") };
        foreach (var rule in _others)
        {
            var item = new MenuFlyoutItem { Text = rule.Name };
            item.Click += (_, _) => Add(rule, expand: false);
            copies.Items.Add(item);
        }
        _menu.Items.Add(copies);
    }

    private void Add(ConnectRule rule, bool expand)
    {
        var row = new Row(this, rule with { Enabled = true });
        // Scrollen geht erst, wenn die neue Zeile ihren Platz hat.
        if (expand) row.Loaded += ExpandOnce;
        _rows.Children.Add(row);

        void ExpandOnce(object sender, RoutedEventArgs e)
        {
            row.Loaded -= ExpandOnce;
            DispatcherQueue.TryEnqueue(row.Expand);
        }
    }

    private void MoveUp(Row row)
    {
        var index = _rows.Children.IndexOf(row);
        if (index < 1) return;
        _rows.Children.RemoveAt(index);
        _rows.Children.Insert(index - 1, row);
    }

    private sealed class Row : UserControl
    {
        private readonly CheckBox _enabled = new() { MinWidth = 0 };
        private readonly ToggleButton _edit = new() { Content = T("Bearbeiten"), FontSize = 12, Padding = new(8, 2, 8, 3) };
        private readonly TextBox _name = new() { Header = T("Name"), MaxLength = 40 };
        private readonly TextBox _target = new() { Header = T("Empfänger"), PlaceholderText = T("leer für einen Befehl") };
        private readonly TextBox _text = new() { Header = T("Nachricht oder Befehl") };
        private readonly ComboBox _when = new() { Header = T("Wann"), HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = new[] { T("Vor den Channels"), T("Nach den Channels") } };
        private readonly TextBox _wait = new() { Header = T("Danach warten (Sek.)"), MaxLength = 2 };

        private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Foreground = Ui.AlertBrush, Visibility = Visibility.Collapsed };

        public Row(ConnectRulesEditor owner, ConnectRule rule)
        {
            _enabled.IsChecked = rule.Enabled;
            (_name.Text, _target.Text, _text.Text, _wait.Text) = (rule.Name, rule.Target, rule.Text, $"{rule.WaitSeconds}");
            _when.SelectedIndex = rule.AfterJoin ? 1 : 0;
            ShowTitle();
            _name.TextChanged += (_, _) => ShowTitle();

            var up = Small("↑", T("Früher ausführen"));
            up.Click += (_, _) => owner.MoveUp(this);
            var remove = Small(T("Entfernen"), null);
            remove.Click += (_, _) => owner._rows.Children.Remove(this);

            var fields = new StackPanel
            {
                Spacing = 8, Margin = new(28, 0, 0, 8), Visibility = Visibility.Collapsed,
                Children =
                {
                    _error, _name, _target, _text,
                    Hint(T("$konto, $passwort und $me (dein Nick) werden ersetzt. [$konto] entfällt, wenn oben kein Konto steht. Schreib dein Passwort nicht direkt hierher, der Text wird gespeichert.")),
                    Hint(T("Trag den Dienst möglichst mit Server ein, z. B. Q@CServe.quakenet.org. Einen Nick ohne Server kann in manchen Netzen jeder tragen und so dein Passwort bekommen.")),
                    Columns(_when, _wait),
                },
            };
            _edit.Checked += (_, _) => fields.Visibility = Visibility.Visible;
            _edit.Unchecked += (_, _) => fields.Visibility = Visibility.Collapsed;

            var header = new Grid
            {
                ColumnSpacing = 4,
                ColumnDefinitions = { new() { Width = new(1, GridUnitType.Star) }, new() { Width = GridLength.Auto }, new() { Width = GridLength.Auto }, new() { Width = GridLength.Auto } },
                Children = { _enabled, up, _edit, remove },
            };
            Grid.SetColumn(up, 1);
            Grid.SetColumn(_edit, 2);
            Grid.SetColumn(remove, 3);
            Content = new StackPanel { Children = { header, fields } };
        }

        public ConnectRule Rule => new()
        {
            Name = Title, Enabled = _enabled.IsChecked == true, Target = _target.Text.Trim(), Text = _text.Text.Trim(), AfterJoin = _when.SelectedIndex == 1,
            WaitSeconds = _wait.Text.Trim() is { Length: > 0 } wait ? int.TryParse(wait, out var seconds) ? seconds : -1 : 0,
        };

        private string Title => _name.Text.Trim() is { Length: > 0 } name ? name : T("Ohne Namen");

        /// <returns>Ob an der Regel etwas nicht geht.</returns>
        public bool ShowError()
        {
            _error.Text = Rule.Check() ?? "";
            _error.Visibility = Ui.ShowText(_error.Text);
            return _error.Text.Length > 0;
        }

        public void Expand()
        {
            _edit.IsChecked = true;
            UpdateLayout(); // Sonst zählen die eben aufgeklappten Felder beim Scrollen noch nicht mit.
            StartBringIntoView();
        }

        private void ShowTitle() => _enabled.Content = new TextBlock { Text = Title, TextTrimming = TextTrimming.CharacterEllipsis };

        private static Button Small(string text, string? tip)
        {
            var button = new Button { Content = text, FontSize = 12, Padding = new(8, 2, 8, 3) };
            if (tip is not null) ToolTipService.SetToolTip(button, tip);
            return button;
        }

        private static TextBlock Hint(string text) => new() { Text = text, FontSize = 12, Opacity = 0.75, TextWrapping = TextWrapping.Wrap };

        private static Grid Columns(FrameworkElement left, FrameworkElement right)
        {
            Grid.SetColumn(right, 1);
            return new Grid { ColumnSpacing = 8, ColumnDefinitions = { new() { Width = new(1, GridUnitType.Star) }, new() { Width = new(1, GridUnitType.Star) } }, Children = { left, right } };
        }
    }
}

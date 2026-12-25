using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace IrcClient;

/// <summary>Belegt Tastenkürzel: auf ein Kürzel klicken, dann die neue Taste drücken. Alles gilt erst nach dem Speichern.</summary>
public sealed class ShortcutsDialog : ContentDialog
{
    private readonly AppSettings _settings;
    private KeyBindings _bindings;
    private readonly StackPanel _actions = new() { Spacing = 4 };
    private readonly StackPanel _commands = new() { Spacing = 4 };
    private readonly TextBlock _hint = new() { TextWrapping = TextWrapping.Wrap, MinHeight = 36 };
    /// <summary>Der Knopf, der gerade auf eine Taste wartet.</summary>
    private (Button Button, Func<KeyChord?, IReadOnlyList<string>> Assign)? _recording;

    public ShortcutsDialog(AppSettings settings)
    {
        _settings = settings;
        _bindings = new(settings.Shortcuts, settings.CommandShortcuts);
        Title = T("Tastenkürzel");
        PrimaryButtonText = T("Speichern");
        CloseButtonText = T("Abbrechen");
        Resources["ContentDialogMaxWidth"] = 640d;

        var add = new Button { Content = T("Kürzel für einen Befehl hinzufügen") };
        add.Click += (_, _) =>
        {
            _bindings.AddCommand();
            Fill();
        };
        var reset = new Button { Content = T("Alle Vorgaben wiederherstellen") };
        reset.Click += (_, _) =>
        {
            _bindings.ResetAll();
            // Eigene Kürzel bleiben, die Vorgaben treten hinter ihnen zurück.
            _hint.Text = T("Die Vorgaben gelten wieder. Eigene Kürzel für Befehle bleiben.");
            Fill();
        };

        var list = new StackPanel
        {
            Spacing = 4, Padding = new(0, 0, 14, 0),
            Children =
            {
                _actions,
                new TextBlock { Text = T("Eigene Befehle"), Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"], Margin = new(0, 12, 0, 0) },
                new TextBlock { Text = T("Zum Beispiel /join #linux, /away Pause oder ein Alias aus deinen Skripten. Wirkt im Chat, in dem du gerade tippst."), TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.75 },
                _commands, add,
            },
        };
        var panel = new Grid { Width = 500, RowSpacing = 8 };
        panel.RowDefinitions.Add(new() { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new() { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new() { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var intro = new TextBlock { Text = T("Klick auf ein Kürzel und drück die neue Taste. Entf entfernt es, Esc bricht ab."), TextWrapping = TextWrapping.Wrap };
        var scroll = new ScrollViewer { Content = list, Height = 360 };
        foreach (var (element, row) in new (FrameworkElement, int)[] { (intro, 0), (scroll, 1), (_hint, 2), (reset, 3) })
        {
            Grid.SetRow(element, row);
            panel.Children.Add(element);
        }
        Content = panel;

        PreviewKeyDown += OnKey;
        PrimaryButtonClick += OnSave;
        Fill();
    }

    private void Fill()
    {
        _recording = null;
        _actions.Children.Clear();
        foreach (var action in KeyBindings.Actions)
        {
            var keys = KeyButton(_bindings.Chord(action.Id), action.Title, chord => _bindings.Assign(action.Id, chord));
            var reset = IconButton("\uE7A7", T("Vorgabe wiederherstellen"), () =>
            {
                _bindings.Reset(action.Id);
                Fill();
            });
            reset.Opacity = _bindings.Overrides.ContainsKey(action.Id) ? 1 : 0;
            reset.IsEnabled = reset.Opacity > 0;
            _actions.Children.Add(Row(new TextBlock { Text = action.Title, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }, keys, reset));
        }

        _commands.Children.Clear();
        foreach (var command in _bindings.Commands)
        {
            var text = new TextBox { Text = command.Command, PlaceholderText = T("Befehl, z. B. /join #linux") };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(text, T("Befehl"));
            text.TextChanged += (_, _) => command.Command = text.Text;
            var keys = KeyButton(KeyChord.Parse(command.Keys), T("Befehl"), chord => _bindings.Assign(command, chord));
            _commands.Children.Add(Row(text, keys, IconButton("\uE74D", T("Entfernen"), () =>
            {
                _bindings.RemoveCommand(command);
                Fill();
            })));
        }
    }

    private Button KeyButton(KeyChord? chord, string title, Func<KeyChord?, IReadOnlyList<string>> assign)
    {
        var button = new Button { Content = chord?.Display ?? T("keins"), Width = 170 };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, T("Kürzel für {0}: {1}", title, button.Content));
        button.Click += (_, _) =>
        {
            if (_recording is { } other && other.Button != button) Fill();
            button.Content = T("Taste drücken …");
            button.Focus(FocusState.Programmatic);
            _recording = (button, assign);
            _hint.Text = "";
        };
        button.LostFocus += (_, _) =>
        {
            if (_recording?.Button != button) return;
            _recording = null;
            button.Content = chord?.Display ?? T("keins");
        };
        return button;
    }

    private void OnKey(object sender, KeyRoutedEventArgs e)
    {
        if (_recording is not { } recording) return;
        e.Handled = true;
        if (Ui.IsModifier(e.Key)) return;
        var chord = Ui.Chord(e.Key);
        if (chord is { Ctrl: false, Alt: false, Shift: false, Key: "Escape" })
        {
            Fill();
            return;
        }
        if (chord is { Ctrl: false, Alt: false, Shift: false, Key: "Delete" or "Back" }) recording.Assign(null);
        else if (chord.Problem() is { } problem)
        {
            _hint.Text = $"{chord.Display}: {problem}";
            return;
        }
        else if (recording.Assign(chord) is { Count: > 0 } lost)
            _hint.Text = T("{0} war belegt und ist jetzt frei bei: {1}", chord.Display, string.Join(", ", lost));
        // Erst nach dem Tastendruck neu aufbauen, sonst löst die Leertaste den nächsten Knopf aus.
        _recording = null;
        DispatcherQueue.TryEnqueue(Fill);
    }

    private void OnSave(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        // Ohne Kürzel ginge der getippte Befehl beim Speichern verloren.
        if (_bindings.Commands.Any(c => c.Command.Trim().Length > 0 && c.Keys.Length == 0))
        {
            _hint.Text = T("Ein Befehl hat noch kein Kürzel. Belege eins oder entferne die Zeile.");
            args.Cancel = true;
            return;
        }
        _settings.Shortcuts = new(_bindings.Overrides);
        _settings.CommandShortcuts = [.. _bindings.Commands.Where(c => c.Command.Trim().Length > 0)
            .Select(c => new CommandShortcut { Keys = c.Keys, Command = CommandShortcut.Normalize(c.Command) })];
        _settings.Save();
    }

    private static Grid Row(FrameworkElement name, FrameworkElement keys, FrameworkElement button)
    {
        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        foreach (var (element, column) in new[] { (name, 0), (keys, 1), (button, 2) })
        {
            Grid.SetColumn(element, column);
            row.Children.Add(element);
        }
        return row;
    }

    private static Button IconButton(string glyph, string text, Action run)
    {
        var button = new Button { Content = new FontIcon { Glyph = glyph, FontSize = 14 }, Style = (Style)Application.Current.Resources["IconButton"] };
        ToolTipService.SetToolTip(button, text);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, text);
        button.Click += (_, _) => run();
        return button;
    }
}

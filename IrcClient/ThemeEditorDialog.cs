using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Media;
using SkiaSharp;
using Windows.UI;

namespace IrcClient;

/// <summary>Farben und Schrift ändern und sofort sehen, ohne die JSON-Datei anzufassen.</summary>
public sealed class ThemeEditorDialog : ContentDialog, ITallDialog
{
    private readonly Action<ColorTheme> _apply;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(80) };
    private readonly Border _sample = new() { CornerRadius = new(8), BorderThickness = new(1), BorderBrush = Ui.LineBrush };
    private readonly StackPanel _colors = new() { Spacing = 6 };
    private readonly TextBox _name = new() { Header = T("Name"), MaxLength = 60 };
    private readonly ComboBox _font = new() { Header = T("Schriftart im Chat"), HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Slider _size = new() { Header = T("Schriftgröße im Chat"), Minimum = ColorTheme.MinFontSize, Maximum = ColorTheme.MaxFontSize, StepFrequency = 1 };
    private readonly TextBlock _hint = new() { FontSize = 12, Opacity = 0.75, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };

    /// <summary>Das Theme mit den Farben so, wie sie gewählt wurden.</summary>
    private ColorTheme _draft = ColorTheme.BuiltIn[0];
    /// <summary>Die Datei, aus der es stammt, und ihr Name darin. Mitgelieferte Themes haben keine.</summary>
    private (string Path, string Name)? _source;
    private bool _isLoading;

    /// <param name="current">Das gewählte Theme, von ihm geht der Editor aus.</param>
    /// <param name="isDark">Ob die Oberfläche gerade dunkel ist, falls kein Farbtheme gewählt ist.</param>
    /// <param name="apply">Färbt die ganze App mit dem Entwurf.</param>
    public ThemeEditorDialog(string current, bool isDark, Action<ColorTheme> apply)
    {
        _apply = apply;
        Title = T("Theme bearbeiten");
        PrimaryButtonText = T("Speichern");
        CloseButtonText = T("Abbrechen");
        DefaultButton = ContentDialogButton.Primary;

        var names = ColorTheme.BuiltIn.Select(t => t.Name).Concat(ThemeManager.Custom(out _).Select(t => t.Name)).Distinct().ToList();
        var start = names.Contains(current) ? current
            : current == ThemeManager.Dark || (current == ThemeManager.System && isDark) ? "Mitternacht" : "mIRC Klassik";
        var basis = new ComboBox { Header = T("Ausgehen von"), HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = names.Select(T).ToList() };
        basis.SelectedIndex = names.IndexOf(start);
        basis.SelectionChanged += (_, _) => { if (basis.SelectedIndex >= 0) Load(names[basis.SelectedIndex]); };

        _font.ItemsSource = new[] { T("Schrift des Systems") }.Concat(SKFontManager.Default.FontFamilies.Distinct().Order(StringComparer.CurrentCultureIgnoreCase)).ToList();
        _font.SelectionChanged += (_, _) => Change(_draft with { Font = _font.SelectedIndex > 0 ? (string)_font.SelectedItem : "" });
        _size.ValueChanged += (_, e) => Change(_draft with { FontSize = (int)Math.Round(e.NewValue) });

        var folder = Sections.Button("\uE8B7", T("Theme-Ordner öffnen"));
        folder.Click += (_, _) =>
        {
            if (!Ui.OpenFolder(AppSettings.ThemeFolder)) folder.Content = AppSettings.ThemeFolder;
        };

        var options = new StackPanel
        {
            Spacing = 12, Padding = new(0, 0, 14, 0),
            Children = { Sections.Card("", basis, _name), Sections.Card(T("Farben"), _colors), Sections.Card(T("Schrift"), _font, _size, _hint), folder },
        };
        var layout = new Grid { MaxWidth = 760, RowSpacing = 10, RowDefinitions = { new() { Height = GridLength.Auto }, new() { Height = GridLength.Auto }, new() } };
        var scroll = new ScrollViewer { Content = options };
        Grid.SetRow(_error, 1);
        Grid.SetRow(scroll, 2);
        layout.Children.Add(_sample);
        layout.Children.Add(_error);
        layout.Children.Add(scroll);
        Content = layout;

        // Beim Ziehen im Farbwähler kommen sehr viele Änderungen, die ganze App folgt ihnen gebündelt.
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            _apply(_draft.MakeReadable());
        };
        PrimaryButtonClick += (_, e) => e.Cancel = !TrySave();
        Closed += (_, _) => _timer.Stop();
        Opened += (_, _) => _apply(_draft.MakeReadable());
        Load(start);
    }

    /// <summary>Unter diesem Namen wurde gespeichert, null beim Abbrechen.</summary>
    public string? SavedName { get; private set; }

    private void Load(string name)
    {
        _isLoading = true;
        var builtIn = ColorTheme.BuiltIn.FirstOrDefault(t => t.Name == name);
        var file = builtIn is null ? ColorTheme.Find(AppSettings.ThemeFolder, name) : null;
        _draft = builtIn ?? file?.Theme ?? ColorTheme.BuiltIn[0];
        _source = file is { } found ? (found.Path, name) : null;
        _name.Text = _source is null ? CopyName(T(name)) : name;

        var fonts = (List<string>)_font.ItemsSource;
        if (_draft.Font.Length > 0 && !fonts.Contains(_draft.Font)) _font.ItemsSource = fonts.Append(_draft.Font).ToList();
        _font.SelectedIndex = _draft.Font.Length > 0 ? ((List<string>)_font.ItemsSource).IndexOf(_draft.Font) : 0;
        _size.Value = _draft.FontSize;
        ShowColors();
        _isLoading = false;
        Change(_draft);
    }

    private static string CopyName(string name)
    {
        var copy = T("{0} (eigen)", name);
        for (var i = 2; IsTaken(copy); i++) copy = T("{0} (eigen {1})", name, i);
        return copy;
    }

    private static bool IsTaken(string name) => name is ThemeManager.System or ThemeManager.Light or ThemeManager.Dark
        || ColorTheme.BuiltIn.Any(t => t.Name == name) || ColorTheme.Find(AppSettings.ThemeFolder, name) is not null;

    private void Change(ColorTheme draft)
    {
        if (_isLoading) return;
        _draft = draft;
        var shown = draft.MakeReadable();
        ShowSample(shown);
        var adjusted = shown.Text != draft.Text || shown.Panel != draft.Panel || shown.Link != draft.Link || !shown.Nicks.SequenceEqual(draft.Nicks);
        _hint.Text = adjusted ? T("Damit alles lesbar bleibt, zeigt der Client manche Farben etwas anders als gewählt.")
            : T("Die Schrift gilt für den Chatverlauf.");
        _timer.Stop();
        _timer.Start();
    }

    // ---- Farben ----

    private void ShowColors()
    {
        _colors.Children.Clear();
        AddColor(T("Hintergrund"), _draft.Background, c => _draft with { Background = c });
        AddColor(T("Seitenleiste und Fenster"), _draft.Panel, c => _draft with { Panel = c });
        AddColor(T("Text"), _draft.Text, c => _draft with { Text = c });
        AddColor(T("Akzent"), _draft.Accent, c => _draft with { Accent = c });
        AddColor(T("Links"), _draft.Link, c => _draft with { Link = c });
        AddColor(T("Erwähnungen"), _draft.Mention, c => _draft with { Mention = c });

        _colors.Children.Add(new TextBlock { Text = T("Nickfarben") });
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        for (var i = 0; i < _draft.Nicks.Count; i++)
        {
            var index = i;
            row.Children.Add(Swatch(T("Nickfarbe {0}", i + 1), _draft.Nicks[i], 30, c => _draft with { Nicks = [.. _draft.Nicks.Select((n, k) => k == index ? c : n)] }));
        }
        _colors.Children.Add(new ScrollViewer
        {
            Content = row, HorizontalScrollMode = ScrollMode.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new(0, 0, 0, 10),
        });
    }

    private void AddColor(string label, int color, Func<int, ColorTheme> change)
    {
        var line = new Grid { ColumnDefinitions = { new() { Width = new(1, GridUnitType.Star) }, new() { Width = GridLength.Auto } } };
        line.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        var swatch = Swatch(label, color, 56, change);
        Grid.SetColumn(swatch, 1);
        line.Children.Add(swatch);
        _colors.Children.Add(line);
    }

    /// <summary>Ein Farbfeld, das beim Klick den Farbwähler zeigt.</summary>
    private Button Swatch(string label, int color, double width, Func<int, ColorTheme> change)
    {
        var fill = new SolidColorBrush(ThemeManager.ToColor(color));
        var button = new Button
        {
            Width = width, Height = 30, MinWidth = 0, Padding = new(3),
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
            Content = new Border { Background = fill, CornerRadius = new(3), BorderThickness = new(1), BorderBrush = Ui.LineBrush },
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, label);
        ToolTipService.SetToolTip(button, label);
        // Klein und seitlich, damit Beispiel und App beim Wählen sichtbar bleiben. Die Farbe lässt sich auch als #RRGGBB eintippen.
        var picker = new ColorPicker { IsAlphaEnabled = false, IsMoreButtonVisible = false, IsColorPreviewVisible = false, IsColorChannelTextInputVisible = false, Width = 240, Color = fill.Color };
        picker.ColorChanged += (_, e) =>
        {
            fill.Color = e.NewColor;
            Change(change(Value(e.NewColor)));
        };
        button.Flyout = new Flyout { Content = picker, Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Right };
        return button;
    }

    private static int Value(Color c) => c.R << 16 | c.G << 8 | c.B;

    // ---- Beispiel ----

    /// <summary>Ein kleiner Chat mit allem, was das Theme färbt. Er zeigt die Farben auch dort, wo der Dialog die App verdeckt.</summary>
    private void ShowSample(ColorTheme theme)
    {
        static SolidColorBrush Brush(int color, byte alpha = 255) => new(ThemeManager.ToColor(color, alpha));
        var text = Brush(theme.Text);

        TextBlock Line(string value, Brush brush)
        {
            var block = new TextBlock { Text = value, Foreground = brush, FontSize = theme.FontSize, TextWrapping = TextWrapping.Wrap };
            if (theme.Font.Length > 0) block.FontFamily = new FontFamily(theme.Font);
            return block;
        }

        StackPanel Message(string nick, int color, string value, Brush brush)
        {
            var name = Line(nick, Brush(color));
            name.FontWeight = FontWeights.SemiBold;
            return new() { Orientation = Orientation.Horizontal, Spacing = 8, Children = { name, Line(value, brush) } };
        }

        var side = new StackPanel
        {
            Background = Brush(theme.Panel), Padding = new(10, 8, 10, 8), Spacing = 4,
            Children =
            {
                new TextBlock { Text = "#uno", Foreground = text, FontSize = 13, FontWeight = FontWeights.SemiBold },
                new TextBlock { Text = "#linux", Foreground = text, FontSize = 13 },
                new Border
                {
                    Background = Brush(ColorTheme.Readable(theme.Accent, 0xFFFFFF, 4.5)), CornerRadius = new(8), Padding = new(6, 1, 6, 1),
                    HorizontalAlignment = HorizontalAlignment.Left, Child = new TextBlock { Text = "3", Foreground = Brush(0xFFFFFF), FontSize = 11 },
                },
            },
        };
        var mention = Message("cara", theme.Nicks[2 % theme.Nicks.Count], T("@du schau mal"), text);
        mention.Background = Brush(theme.Mention, 0x40);
        var chat = new StackPanel
        {
            Padding = new(10, 8, 10, 8), Spacing = 2,
            Children =
            {
                Message("anna", theme.Nicks[0], T("Guten Morgen!"), text),
                Message("ben", theme.Nicks[1 % theme.Nicks.Count], "https://example.org", Brush(theme.Link)),
                mention,
            },
        };
        var grid = new Grid { Background = Brush(theme.Background), ColumnDefinitions = { new() { Width = GridLength.Auto }, new() } };
        Grid.SetColumn(chat, 1);
        grid.Children.Add(side);
        grid.Children.Add(chat);
        _sample.Child = grid;
    }

    // ---- Speichern ----

    private bool TrySave()
    {
        var name = _name.Text.Trim();
        var keepsFile = _source is { } source && source.Name == name;
        var error = name.Length == 0 ? T("Gib dem Theme einen Namen.")
            : !keepsFile && IsTaken(name) ? T("Ein Theme mit diesem Namen gibt es schon.")
            : null;
        if (error is null)
        {
            try
            {
                (_draft with { Name = name }).Save(AppSettings.ThemeFolder, keepsFile ? _source?.Path : null);
                SavedName = name;
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { error = ex.Message; }
        }
        _error.Text = error;
        _error.Visibility = Visibility.Visible;
        return false;
    }
}

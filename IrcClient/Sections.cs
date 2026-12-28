using Windows.Foundation;

namespace IrcClient;

/// <summary>
/// Die gemeinsamen Bausteine der Fenster: Abschnitte in einem Rahmen und gleich breite Knöpfe mit Zeichen.
/// </summary>
public static class Sections
{
    /// <summary>Ein Abschnitt mit Überschrift. In XAML dasselbe als Border mit dem Stil "Card".</summary>
    public static Border Card(string title, params UIElement[] children)
    {
        var panel = new StackPanel { Spacing = 8 };
        if (title.Length > 0) panel.Children.Add(Title(title));
        foreach (var child in children) panel.Children.Add(child);
        return new Border { Style = (Style)Application.Current.Resources["Card"], Child = panel };
    }

    public static TextBlock Title(string text) => new() { Text = text, Style = (Style)Application.Current.Resources["CardTitle"] };

    /// <summary>Knöpfe, die zusammengehören.</summary>
    public static ButtonRow Buttons(params UIElement[] buttons)
    {
        var row = new ButtonRow();
        foreach (var button in buttons) row.Children.Add(button);
        return row;
    }

    /// <summary>Ein Knopf mit Zeichen vor dem Text.</summary>
    public static Button Button(string glyph, string text)
    {
        var button = new Button { Content = Label(glyph, text) };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, text);
        return button;
    }

    public static StackPanel Label(string glyph, string text) => new()
    {
        Orientation = Orientation.Horizontal, Spacing = 8,
        Children = { new FontIcon { Glyph = glyph, FontSize = 14 }, new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center } },
    };
}

/// <summary>
/// Ordnet Knöpfe in gleich breite Spalten, so breit wie der längste, und bricht um, wenn der Platz nicht reicht.
/// Mit <see cref="Fill"/> teilen sie sich die ganze Breite.
/// </summary>
public sealed partial class ButtonRow : Panel
{
    private const double Gap = 8;
    private double _width, _height;
    private int _columns = 1;

    public bool Fill { get; set; }

    private List<UIElement> Shown => [.. Children.Where(c => c.Visibility == Visibility.Visible)];

    protected override Size MeasureOverride(Size availableSize)
    {
        var shown = Shown;
        if (shown.Count == 0) return new(0, 0);
        _width = _height = 0;
        foreach (var child in shown)
        {
            if (child is FrameworkElement element) element.HorizontalAlignment = HorizontalAlignment.Stretch;
            child.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            _width = Math.Max(_width, child.DesiredSize.Width);
            _height = Math.Max(_height, child.DesiredSize.Height);
        }
        var available = double.IsInfinity(availableSize.Width) ? shown.Count * (_width + Gap) : availableSize.Width;
        _columns = Math.Clamp((int)((available + Gap) / (_width + Gap)), 1, shown.Count);
        var share = (available - Gap * (_columns - 1)) / _columns;
        _width = Fill ? share : Math.Min(share, Math.Max(_width, 160));
        foreach (var child in shown) child.Measure(new(_width, _height));
        var rows = (shown.Count + _columns - 1) / _columns;
        return new(_columns * _width + (_columns - 1) * Gap, rows * _height + (rows - 1) * Gap);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var shown = Shown;
        for (var i = 0; i < shown.Count; i++)
            shown[i].Arrange(new(i % _columns * (_width + Gap), i / _columns * (_height + Gap), _width, _height));
        return finalSize;
    }
}

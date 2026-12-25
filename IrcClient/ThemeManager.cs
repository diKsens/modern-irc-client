using Microsoft.UI;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace IrcClient;

/// <summary>
/// Färbt die Oberfläche um. Statt jede Vorlage zu überschreiben, ändert es die Farben der gemeinsam genutzten
/// Pinsel aus den WinUI-Ressourcen, damit wechseln auch Menüs und Dialoge sofort.
/// </summary>
public static class ThemeManager
{
    /// <remarks>Diese Namen stehen in den Einstellungen, deshalb bleiben sie in jeder Sprache gleich. Übersetzt werden sie erst beim Anzeigen.</remarks>
    public const string System = "Wie das System", Light = "Hell", Dark = "Dunkel";

    private static readonly Dictionary<SolidColorBrush, Color> Originals = new(ReferenceEqualityComparer.Instance);

    public static List<ColorTheme> Custom(out List<string> errors) => ColorTheme.LoadFolder(AppSettings.ThemeFolder, out errors);

    public static bool IsColorTheme(string name) => name is not (System or Light or Dark);

    public static void Apply(string name, IEnumerable<FrameworkElement> roots)
    {
        Apply(Find(name), name, roots);
    }

    public static ColorTheme? Find(string name) => ColorTheme.BuiltIn.Concat(Custom(out _)).FirstOrDefault(t => t.Name == name);

    /// <summary>Zeigt auch ein noch nicht gespeichertes Theme, für die Vorschau im Editor.</summary>
    public static void Apply(ColorTheme? theme, string name, IEnumerable<FrameworkElement> roots)
    {
        foreach (var (brush, color) in Originals) brush.Color = color;
        ChatText.UseTheme(theme);
        Ui.UseTheme(theme);
        var requested = theme switch
        {
            { IsDark: true } => ElementTheme.Dark,
            { IsDark: false } => ElementTheme.Light,
            _ => name switch { Light => ElementTheme.Light, Dark => ElementTheme.Dark, _ => ElementTheme.Default },
        };
        foreach (var root in roots) root.RequestedTheme = requested;
        if (roots.FirstOrDefault() is { } first) ChatText.UseBackground(first.ActualTheme == ElementTheme.Dark);
        // Erst danach färben, weil der Wechsel zwischen hell und dunkel die Pinsel zurücksetzen kann.
        if (theme is not null) Paint(theme);
    }

    private static void Paint(ColorTheme theme)
    {
        var accents = new[] { "SystemAccentColor", "SystemAccentColorLight1", "SystemAccentColorLight2", "SystemAccentColorLight3", "SystemAccentColorDark1", "SystemAccentColorDark2", "SystemAccentColorDark3" }
            .Select(key => Application.Current.Resources.TryGetValue(key, out var value) && value is Color color ? Value(color) : -1).ToHashSet();
        // Uno zeigt ausgewählte Einträge immer weiß, also muss die Akzentfläche dafür dunkel genug sein.
        var accent = ColorTheme.Readable(theme.Accent, 0xFFFFFF, 4.5);
        var ink = theme.IsDark ? 0xFFFFFF : 0;

        foreach (var (key, brush) in Brushes(Application.Current.Resources, theme.IsDark ? "Default" : "Light"))
        {
            var original = Originals.TryGetValue(brush, out var known) ? known : Originals[brush] = brush.Color;
            if (original.A == 0) continue;
            var value = Value(original);
            var color = key switch
            {
                "ApplicationPageBackgroundThemeBrush" => theme.Background,
                "LayerFillColorDefaultBrush" => theme.Panel,
                "ControlFillColorInputActiveBrush" or "TextControlBackgroundFocused" => theme.Background,
                _ when key.StartsWith("TextOnAccent") || key.StartsWith("ListViewItemForegroundSelected") => 0xFFFFFF,
                _ when key.StartsWith("AccentTextFill") && accents.Contains(value) => theme.Link,
                _ when accents.Contains(value) => accent,
                _ when value == ink => theme.Text,
                // Undurchsichtige Grautöne sind Flächen von Menüs, Dialogen und Eingabefeldern.
                _ when original.A == 255 && IsGray(original) && (theme.IsDark ? original.R < 0x50 : original.R > 0xE0) => theme.Panel,
                _ => value,
            };
            var alpha = key is "ApplicationPageBackgroundThemeBrush" or "LayerFillColorDefaultBrush" ? (byte)255 : original.A;
            brush.Color = ToColor(color, alpha);
        }
    }

    private static IEnumerable<(string Key, SolidColorBrush Brush)> Brushes(ResourceDictionary resources, string theme)
    {
        foreach (var merged in resources.MergedDictionaries)
            foreach (var found in Brushes(merged, theme)) yield return found;
        if (!resources.ThemeDictionaries.TryGetValue(theme, out var themed) || themed is not ResourceDictionary dictionary) yield break;
        foreach (var key in dictionary.Keys.OfType<string>().ToList())
            if (dictionary.TryGetValue(key, out var value) && value is SolidColorBrush brush) yield return (key, brush);
    }

    private static bool IsGray(Color c) => Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B)) < 8;

    private static int Value(Color c) => c.R << 16 | c.G << 8 | c.B;

    public static Color ToColor(int value, byte alpha = 255) => ColorHelper.FromArgb(alpha, (byte)(value >> 16), (byte)(value >> 8), (byte)value);
}

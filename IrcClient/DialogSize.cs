using Microsoft.UI.Xaml.Media;

namespace IrcClient;

/// <summary>Kurze Rückfragen und Eingaben, die nicht die Breite der anderen Fenster brauchen.</summary>
public interface ISmallDialog;

/// <summary>Fenster mit Liste oder Editor, die auch in der Höhe mit dem Client wachsen und beim Umschalten gleich hoch bleiben.</summary>
public interface ITallDialog;

/// <summary>
/// Fenster mit Reitern: so hoch wie der längste Reiter, höchstens so hoch wie ein <see cref="ITallDialog"/>.
/// So bleibt wenig Inhalt ohne große Leerfläche, und beim Umschalten springt nichts.
/// </summary>
public interface IPagedDialog
{
    /// <summary>Die Seiten, von denen immer eine sichtbar ist.</summary>
    IReadOnlyList<FrameworkElement> PageList { get; }

    /// <summary>Melden, wenn eine Seite länger oder kürzer geworden ist.</summary>
    event Action? PagesChanged;
}

/// <summary>
/// Die gemeinsame Größe aller Fenster: drei Viertel der Clientbreite, in schmalen Clients fast die ganze.
/// Gilt für jeden Dialog von selbst, außer er ist eine reine Textfrage oder ein <see cref="ISmallDialog"/>.
/// Deshalb setzt kein Dialog die Breite seines Inhalts selbst.
/// </summary>
public static class DialogSize
{
    public static double Width(double client) => Math.Max(client * 0.75, Math.Min(640, client - 24));

    /// <summary>
    /// Höhe des Inhalts der Fenster mit Liste oder Editor. Mit Titel und Knöpfen (etwa 180) ist das Fenster in großen Clients
    /// drei Viertel so hoch wie der Client, in niedrigen füllt es ihn fast.
    /// </summary>
    public static double TallHeight(double client) => Math.Max(160, Math.Max(client * 0.75 - 180, Math.Min(560, client - 230)));

    /// <summary>Vor dem Anzeigen aufrufen. Die Rückgabe nach dem Schließen ausführen.</summary>
    public static Action Apply(ContentDialog dialog, XamlRoot root)
    {
        CompactButtons(dialog);
        // Der wichtigste Knopf ist in jedem Fenster farbig, auch wo Enter ihn nicht auslöst.
        // Fenster, die mit "Schließen" vorbelegt sind, bleiben so, dort soll nichts zum Bestätigen locken.
        if (dialog.PrimaryButtonText.Length > 0 && dialog.DefaultButton == ContentDialogButton.None)
            dialog.PrimaryButtonStyle = (Style)Application.Current.Resources["AccentButtonStyle"];
        if (dialog is ISmallDialog || dialog.Content is not FrameworkElement content || content is TextBlock) return () => { };
        dialog.Resources["ContentDialogMaxWidth"] = 10000d; // Die Breite gibt der Inhalt vor.
        dialog.Resources["ContentDialogMaxHeight"] = 10000d; // Sonst ist bei 756 Schluss, auch in hohen Fenstern.

        void Resize()
        {
            // Rand des Dialogs links und rechts, oben und unten dazu Titel und Knöpfe.
            content.Width = Math.Max(0, Width(root.Size.Width) - 50);
            if (dialog is ITallDialog) content.Height = TallHeight(root.Size.Height);
            if (dialog is IPagedDialog paged) content.Height = FitHeight(content, paged, TallHeight(root.Size.Height));
        }

        void OnChanged(XamlRoot sender, XamlRootChangedEventArgs args) => Resize();

        Resize();
        root.Changed += OnChanged;
        if (dialog is not IPagedDialog pages) return () => root.Changed -= OnChanged;
        // Vor dem Öffnen haben die Bedienelemente noch keine Vorlage, erst danach stimmt die gemessene Höhe.
        dialog.Opened += (_, _) => Resize();
        pages.PagesChanged += Resize;
        return () =>
        {
            root.Changed -= OnChanged;
            pages.PagesChanged -= Resize;
        };
    }

    /// <summary>Misst das Fenster mit jeder Seite einzeln. Darunter bleibt genug für Listen und Aufklappfelder.</summary>
    private static double FitHeight(FrameworkElement content, IPagedDialog dialog, double max)
    {
        var pages = dialog.PageList;
        var shown = pages.Select(p => p.Visibility).ToList();
        content.Height = double.NaN;
        var needed = 0d;
        foreach (var page in pages)
        {
            foreach (var other in pages) other.Visibility = Ui.Show(other == page);
            content.InvalidateMeasure();
            content.Measure(new(content.Width, double.PositiveInfinity));
            needed = Math.Max(needed, content.DesiredSize.Height);
        }
        for (var i = 0; i < pages.Count; i++) pages[i].Visibility = shown[i];
        content.InvalidateMeasure();
        return Math.Min(max, Math.Max(needed, 440));
    }

    /// <summary>Die Knöpfe unten stehen rechts und sind nur so breit wie nötig, statt sich über die ganze Breite zu ziehen.</summary>
    private static void CompactButtons(ContentDialog dialog) => dialog.Opened += (sender, _) =>
    {
        // Die Spalten der Knopfreihe teilen sich die Breite. Steht die Reihe rechts, sind sie so breit wie der längste Knopf.
        if (Find(sender, "CommandSpace") is not { } row) return;
        row.HorizontalAlignment = HorizontalAlignment.Right;
        foreach (var name in (string[])["PrimaryButton", "SecondaryButton", "CloseButton"])
            if (Find(row, name) is { } button) button.MinWidth = 130;
    };

    private static FrameworkElement? Find(DependencyObject parent, string name)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is FrameworkElement element && element.Name == name) return element;
            if (Find(child, name) is { } found) return found;
        }
        return null;
    }

    /// <summary>Dieselbe Breite für Einblendungen, die keine Dialoge sind.</summary>
    public static void Follow(FrameworkElement overlay, FrameworkElement panel)
    {
        overlay.SizeChanged += (_, _) =>
        {
            if (overlay.XamlRoot is { } root) panel.MaxWidth = Width(root.Size.Width);
        };
    }
}

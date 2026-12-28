namespace IrcClient;

/// <summary>Kurze Rückfragen und Eingaben, die nicht die Breite der anderen Fenster brauchen.</summary>
public interface ISmallDialog;

/// <summary>Fenster mit Liste oder Editor, die auch in der Höhe mit dem Client wachsen und beim Umschalten gleich hoch bleiben.</summary>
public interface ITallDialog;

/// <summary>
/// Die gemeinsame Größe aller Fenster: drei Viertel der Clientbreite, in schmalen Clients fast die ganze.
/// Gilt für jeden Dialog von selbst, außer er ist eine reine Textfrage oder ein <see cref="ISmallDialog"/>.
/// Deshalb setzt kein Dialog die Breite seines Inhalts selbst.
/// </summary>
public static class DialogSize
{
    public static double Width(double client) => Math.Max(client * 0.75, Math.Min(640, client - 24));

    /// <summary>Höhe der Fenster mit Liste oder Editor: in großen Clients etwa drei Viertel, in niedrigen fast alles.</summary>
    public static double TallHeight(double client) => Math.Max(160, Math.Max(client * 0.8 - 200, Math.Min(560, client - 230)));

    /// <summary>Vor dem Anzeigen aufrufen. Die Rückgabe nach dem Schließen ausführen.</summary>
    public static Action Apply(ContentDialog dialog, XamlRoot root)
    {
        if (dialog is ISmallDialog || dialog.Content is not FrameworkElement content || content is TextBlock) return () => { };
        dialog.Resources["ContentDialogMaxWidth"] = 10000d; // Die Breite gibt der Inhalt vor.
        dialog.Resources["ContentDialogMaxHeight"] = 10000d; // Sonst ist bei 756 Schluss, auch in hohen Fenstern.

        void Resize()
        {
            // Rand des Dialogs links und rechts, oben und unten dazu Titel und Knöpfe.
            content.Width = Math.Max(0, Width(root.Size.Width) - 50);
            if (dialog is ITallDialog) content.Height = TallHeight(root.Size.Height);
        }

        void OnChanged(XamlRoot sender, XamlRootChangedEventArgs args) => Resize();

        Resize();
        root.Changed += OnChanged;
        return () => root.Changed -= OnChanged;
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

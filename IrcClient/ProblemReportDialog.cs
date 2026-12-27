using System.Diagnostics;
using Windows.ApplicationModel.DataTransfer;

namespace IrcClient;

/// <summary>
/// Zeigt den Fehlerbericht vollständig und gibt ihn nur auf Knopfdruck weiter. Von selbst wird nichts gesendet.
/// Was angezeigt wird, ist genau das, was kopiert oder gespeichert wird.
/// </summary>
public sealed class ProblemReportDialog : ContentDialog
{
    private readonly string _report;
    private readonly TextBlock _status = Hint("");

    public ProblemReportDialog(string report, bool afterCrash)
    {
        _report = report;
        Title = T("Fehlerbericht");
        CloseButtonText = T("Schließen");

        var copy = new Button { Content = T("Kopieren") };
        copy.Click += OnCopy;
        var save = new Button { Content = T("Als Datei speichern") };
        save.Click += OnSave;
        var issue = new Button { Content = T("Meldung auf GitHub öffnen") };
        issue.Click += OnIssue;

        var intro = T("Der Bericht enthält keine Chats, Nicks, Channelnamen oder Passwörter. Gesendet wird nichts: Du entscheidest, ob und wem du ihn gibst. Meldungen auf GitHub sind öffentlich.");
        if (afterCrash) intro = T("Beim letzten Mal ist ein unerwarteter Fehler aufgetreten.") + " " + intro;

        Content = new StackPanel
        {
            Spacing = 10, Width = 440,
            Children =
            {
                Hint(intro),
                // AcceptsReturn muss vor Text stehen, sonst bleibt nur die erste Zeile.
                new TextBox
                {
                    AcceptsReturn = true, Text = report, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, IsSpellCheckEnabled = false,
                    FontFamily = new FontFamily("Consolas, monospace"), FontSize = 12, Height = 260,
                },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { copy, save } },
                issue,
                _status,
            },
        };
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        var data = new DataPackage();
        data.SetText(_report);
        Clipboard.SetContent(data);
        _status.Text = T("In die Zwischenablage kopiert.");
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (documents.Length == 0) documents = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var target = Path.Combine(documents, $"modern-irc-client-fehlerbericht-{DateTime.Now:yyyy-MM-dd-HHmmss}.txt");
        try
        {
            Directory.CreateDirectory(documents);
            File.WriteAllText(target, _report);
            _status.Text = T("Gesichert in {0}.", target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _status.Text = T("Das hat nicht geklappt: {0}", ex.Message); }
    }

    /// <summary>Öffnet nur die leere Seite im Browser. Den Bericht fügt der Nutzer selbst ein.</summary>
    private void OnIssue(object sender, RoutedEventArgs e)
    {
        var address = Updater.Repository.TrimEnd('/') + "/issues/new";
        try
        {
            Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })?.Dispose();
            _status.Text = T("Kopiere den Bericht und füge ihn dort ein.");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or FileNotFoundException) { _status.Text = address; }
    }

    private static TextBlock Hint(string text) => new() { Text = text, FontSize = 12, Opacity = 0.75, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
}

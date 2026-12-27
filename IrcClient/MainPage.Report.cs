using System.Runtime.InteropServices;
using System.Text;

namespace IrcClient;

public sealed partial class MainPage
{
    private Task ShowProblemReportAsync(bool afterCrash = false) => ShowAsync(new ProblemReportDialog(BuildProblemReport(), afterCrash));

    /// <summary>Nur Angaben über Programm, System, Schalter und Verbindungen. Freie Eingaben des Nutzers kommen nicht vor.</summary>
    private string BuildProblemReport()
    {
        static string OnOff(bool on) => on ? T("ja") : T("nein");
        var s = _settings;
        var theme = s.ThemeName ?? ThemeManager.System;
        // Eigene Themes heißen, wie der Nutzer will.
        if (theme != ThemeManager.System && theme != ThemeManager.Light && theme != ThemeManager.Dark && ColorTheme.BuiltIn.All(t => t.Name != theme)) theme = T("eigenes");
        var size = XamlRoot is { } root ? $"{root.Size.Width:F0}×{root.Size.Height:F0}, {root.RasterizationScale * 100:F0} %" : "?";

        var text = new StringBuilder()
            .AppendLine($"Modern IRC Client {_updater.CurrentVersion}")
            .AppendLine($"{T("Erstellt")}: {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC")
            .AppendLine($"System: {RuntimeInformation.OSDescription}, {RuntimeInformation.OSArchitecture}, {RuntimeInformation.FrameworkDescription}")
            .AppendLine(T("Prozessoren: {0}, Speicher des Clients: {1} MB", Environment.ProcessorCount, Environment.WorkingSet >> 20))
            .AppendLine(T("Fenster: {0}, Sprache: {1}, Theme: {2}", size, Texts.Language, T(theme)))
            .AppendLine(T("Skripte: {0}, abgeschaltet: {1}", _scripts.Files().Count, s.DisabledScripts.Count))
            .AppendLine()
            .AppendLine($"{T("Einstellungen")}:")
            .AppendLine($"  {T("Kompakte Ansicht")}: {OnOff(s.CompactChat)}")
            .AppendLine($"  {T("Vorschau")}: {(s.ShowPreviews ? s.Previews.ToString() : T("nein"))}, Bouncer: {OnOff(s.PreviewViaBouncer)}")
            .AppendLine($"  {T("Logs")}: {OnOff(s.Logging)}")
            .AppendLine($"  {T("Benachrichtigungen")}: {OnOff(s.Notifications)}")
            .AppendLine($"  {T("Antworten und Reaktionen")}: {OnOff(s.ShowReplies)}")
            .AppendLine($"  {T("Vorschläge beim Tippen")}: {OnOff(s.Suggestions)}")
            .AppendLine($"  {T("Verschlüsselte Chats anbieten lassen")}: {OnOff(s.SecureOffers)}")
            .AppendLine($"  {T("Teilen als Link")}: {OnOff(s.ShareUploads)}")
            .AppendLine($"  {T("Abgleich über den Bouncer")}: {OnOff(s.SyncViaBouncer)}")
            .AppendLine($"  {T("Updates automatisch laden")}: {OnOff(s.AutoUpdate)}, {T("eigene Quelle")}: {OnOff(s.UpdateSource.Length > 0)}")
            .AppendLine($"  {T("Freigegebener Port")}: {OnOff(s.DccPort > 0)}")
            .AppendLine();

        if (_sessions.Count == 0) text.AppendLine(T("Kein Netz verbunden."));
        foreach (var session in _sessions) text.AppendLine(session.DescribeForReport());

        text.AppendLine().AppendLine($"{T("Letzte Ereignisse (UTC)")}:");
        var events = ProblemLog.Entries;
        if (events.Count == 0) text.AppendLine(T("keine"));
        foreach (var line in events) text.AppendLine(line);

        if (ProblemLog.LastCrash(AppSettings.Folder) is { } crash)
            text.AppendLine().AppendLine($"{T("Letzter unbehandelter Fehler")}:").AppendLine(crash);
        return text.ToString();
    }
}

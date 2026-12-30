using System.Text;
using System.Text.Json;

namespace IrcClient.Core;

/// <summary>
/// Was beim Abgleich nicht ungefragt dazukommen darf: Befehle, die ein Tastendruck ausführt, und Seiten, bei denen die
/// Vorschau von selbst lädt und damit die eigene Adresse verrät.
/// </summary>
public static class SyncReview
{
    /// <summary>Unter diesem Namen gleicht die Oberfläche die Tastenkürzel ab.</summary>
    public const string Shortcuts = "kuerzel";

    private sealed record Synced(List<CommandShortcut?>? Commands);

    /// <returns>Je neuem oder geändertem Eintrag eine Zeile für den Nutzer, leer, wenn nichts davon dabei ist.</returns>
    public static IReadOnlyList<string> Additions(string name, byte[]? current, byte[] incoming)
    {
        if (name == Shortcuts)
        {
            var known = Commands(current).ToHashSet();
            return [.. Commands(incoming).Where(c => !known.Contains(c)).Select(c => Visible($"{c.Keys}: {c.Command}"))];
        }
        if (name != PreviewWhitelist.FileName) return [];

        // Ohne eigene Datei gilt die mitgelieferte Liste.
        var here = current is null ? PreviewWhitelist.Default : Whitelist(current) ?? PreviewWhitelist.Empty;
        if (Whitelist(incoming) is not { } there) return [];
        return [.. there.Entries.Where(e => (here.Entries.GetValueOrDefault(e.Key) | e.Value) != here.Entries.GetValueOrDefault(e.Key))
            .Select(e => T("Vorschau ohne Nachfrage: {0}", Visible(e.Key)))];
    }

    private static IEnumerable<(string Keys, string Command)> Commands(byte[]? data)
    {
        if (data is null) return [];
        try
        {
            return [.. (JsonSerializer.Deserialize<Synced>(data)?.Commands ?? [])
                .Where(c => c is { Keys.Length: > 0, Command.Length: > 0 })
                .Select(c => (c!.Keys, CommandShortcut.Normalize(c.Command)))];
        }
        catch (JsonException) { return []; }
    }

    private static PreviewWhitelist? Whitelist(byte[] data)
    {
        try { return PreviewWhitelist.Parse(Encoding.UTF8.GetString(data), out _); }
        catch (InvalidDataException) { return null; }
    }

    /// <summary>Zeilenumbrüche und Richtungszeichen könnten einen Befehl harmloser aussehen lassen, als er ist.</summary>
    private static string Visible(string text) => string.Concat(text.ReplaceLineEndings("\n").Select(c =>
        c == '\n' ? " ⏎ " : char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format ? " " : c.ToString()));
}

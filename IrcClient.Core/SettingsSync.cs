using System.Security.Cryptography;
using System.Text.Json;

namespace IrcClient.Core;

/// <summary>
/// Gleicht Themes, Lesezeichen, Whitelist und was die Oberfläche sonst mitgibt über den eigenen Bouncer ab.
/// Jeder Eintrag hat beim Bouncer eine Version. Wer auf einem alten Stand ändert, bekommt den neueren; vorher wird
/// der eigene gesichert.
/// </summary>
public sealed class SettingsSync(string folder)
{
    private const string StateFile = "abgleich.json", ThemeFolder = "themes", ThemePrefix = "themes/";
    private const int MaxFileSize = 2 << 20;
    private static readonly string[] Files = ["lesezeichen.json", PreviewWhitelist.FileName];

    private sealed record Item(long Base, byte[]? Data);
    private sealed record Synced(long Version, byte[]? Data);
    private sealed record Known(long Version, string Hash);

    /// <summary>Gleicht einmal ab.</summary>
    /// <param name="extra">Einträge, die nicht als Datei vorliegen, zum Beispiel Ordner und Tastenkürzel.</param>
    /// <param name="exchange">Schickt die Anfrage zum Bouncer und liefert seine Antwort.</param>
    /// <param name="confirm">
    /// Fragt den Nutzer, bevor neue Befehle auf Tasten oder neue Seiten der Whitelist übernommen werden. Ja übernimmt, nein behält
    /// den Stand hier, null heißt, dass gerade nicht gefragt werden konnte. Ohne Frage wird nichts davon übernommen.
    /// </param>
    /// <returns>Was sich hier geändert hat. Dateien sind dann schon geschrieben, die übrigen Einträge übernimmt die Oberfläche.</returns>
    public async Task<IReadOnlyDictionary<string, byte[]>> RunAsync(IReadOnlyDictionary<string, byte[]> extra, Func<byte[], Task<byte[]>> exchange,
        Func<IReadOnlyList<string>, Task<bool?>>? confirm = null)
    {
        var state = Load();
        var local = Collect(extra);
        var request = local.ToDictionary(e => e.Key, e =>
        {
            var known = state.GetValueOrDefault(e.Key);
            return new Item(known?.Version ?? 0, known?.Hash == Hash(e.Value) ? null : e.Value);
        });
        var answer = JsonSerializer.Deserialize<Dictionary<string, Synced>>(await exchange(JsonSerializer.SerializeToUtf8Bytes(request)))
            ?? throw new IOException(T("Der Abgleich ist fehlgeschlagen."));

        // Wer am Bouncer angemeldet ist, soll den anderen Geräten nicht unbemerkt etwas unterschieben können.
        var risky = answer.Where(e => e.Value.Data is { Length: <= MaxFileSize } && (IsFile(e.Key) || extra.ContainsKey(e.Key)))
            .Select(e => (e.Key, Lines: SyncReview.Additions(e.Key, local.GetValueOrDefault(e.Key), e.Value.Data!)))
            .Where(e => e.Lines.Count > 0).ToList();
        var accepted = risky.Count == 0 ? true : confirm is null ? null : await confirm([.. risky.SelectMany(e => e.Lines)]);
        if (accepted != true)
            foreach (var (name, _) in risky)
            {
                // Abgelehnt: Der Stand gilt als gesehen, beim nächsten Mal ersetzt der hiesige den beim Bouncer.
                if (accepted == false) state[name] = new(answer[name].Version, Hash(answer[name].Data!));
                answer.Remove(name);
            }

        var changed = new Dictionary<string, byte[]>();
        var backedUp = false;
        foreach (var (name, item) in answer)
        {
            if (!IsFile(name) && !extra.ContainsKey(name)) continue; // Aus einer neueren Version oder nicht sicher.
            if (item.Data is null)
            {
                if (local.TryGetValue(name, out var same)) state[name] = new(item.Version, Hash(same));
                continue;
            }
            if (item.Data.Length > MaxFileSize) continue;
            if (local.TryGetValue(name, out var old) && !old.AsSpan().SequenceEqual(item.Data) && !backedUp)
            {
                Backup.Create(folder, Path.Combine(folder, "sicherungen", $"vor-dem-abgleich-{DateTime.Now:yyyy-MM-dd-HHmmss}.zip"));
                backedUp = true;
            }
            if (IsFile(name))
            {
                var target = Path.Combine([folder, .. name.Split('/')]);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                await File.WriteAllBytesAsync(target + ".neu", item.Data);
                File.Move(target + ".neu", target, overwrite: true);
            }
            state[name] = new(item.Version, Hash(item.Data));
            changed[name] = item.Data;
        }
        Directory.CreateDirectory(folder);
        await File.WriteAllBytesAsync(Path.Combine(folder, StateFile), JsonSerializer.SerializeToUtf8Bytes(state));
        return changed;
    }

    private Dictionary<string, byte[]> Collect(IReadOnlyDictionary<string, byte[]> extra)
    {
        var items = new Dictionary<string, byte[]>(extra);
        var themes = Path.Combine(folder, ThemeFolder);
        var names = Files.Concat(Directory.Exists(themes) ? Directory.EnumerateFiles(themes).Select(f => ThemePrefix + Path.GetFileName(f)) : []);
        foreach (var name in names.Where(IsFile))
        {
            var file = new FileInfo(Path.Combine([folder, .. name.Split('/')]));
            if (file.Exists && file.Length <= MaxFileSize) items[name] = File.ReadAllBytes(file.FullName);
        }
        return items;
    }

    /// <summary>Nur diese Dateien, die Namen kommen auch vom Bouncer.</summary>
    private static bool IsFile(string name) => Files.Contains(name)
        || (name.StartsWith(ThemePrefix, StringComparison.Ordinal) && name[ThemePrefix.Length..] is { Length: > 5 and <= 120 } theme
            && theme.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && theme[0] != '.' && !theme.Any(c => char.IsControl(c) || "/\\:*?\"<>|".Contains(c)));

    private Dictionary<string, Known> Load()
    {
        var path = Path.Combine(folder, StateFile);
        try { return File.Exists(path) ? JsonSerializer.Deserialize<Dictionary<string, Known>>(File.ReadAllBytes(path)) ?? [] : []; }
        catch (JsonException) { return []; }
    }

    private static string Hash(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));
}

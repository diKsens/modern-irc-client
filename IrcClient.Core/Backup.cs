using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace IrcClient.Core;

/// <summary>Was in einer Sicherung steckt.</summary>
public sealed record BackupContents(int Networks, IReadOnlyList<string> Themes, IReadOnlyList<string> Scripts, bool HasBookmarks, bool HasWhitelist)
{
    /// <summary>Was die Einstellungen darin von selbst oder auf Tastendruck ausführen.</summary>
    public IReadOnlyList<string> Commands { get; init; } = [];
}

/// <summary>
/// Einstellungen, Themes, Skripte, Lesezeichen und die Whitelist als eine ZIP-Datei. Logs, Posteingang und der Schlüssel für verschlüsselte Chats
/// bleiben draußen: Wer die Datei bekommt, soll weder mitlesen noch sich als der Nutzer ausgeben können.
/// </summary>
public static class Backup
{
    private const string Settings = "settings.json", Bookmarks = "lesezeichen.json", Themes = "themes", Scripts = "scripts", Whitelist = PreviewWhitelist.FileName, Staged = "einlesen.zip";
    private const int MaxFiles = 2000;
    private const long MaxFileSize = 20 << 20, MaxTotalSize = 100 << 20;

    /// <summary>Gehört zu diesem Rechner. Eine fremde Updatequelle könnte sonst sogar Programme unterschieben.</summary>
    private static readonly string[] LocalSettings = ["DownloadFolder", "DccPort", "DccAddress", "UpdateSource"];

    /// <exception cref="IOException">Lesen oder Schreiben geht nicht.</exception>
    public static void Create(string folder, string target) => Guard(() =>
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(target))!);
        var temporary = target + ".neu";
        using (var stream = new FileStream(temporary, FileMode.Create))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            foreach (var name in new[] { Settings, Bookmarks, Whitelist })
                if (File.Exists(Path.Combine(folder, name))) zip.CreateEntryFromFile(Path.Combine(folder, name), name);
            foreach (var part in new[] { Themes, Scripts })
                if (Directory.Exists(Path.Combine(folder, part)))
                    foreach (var file in Directory.EnumerateFiles(Path.Combine(folder, part)))
                        if (IsSafeName(Path.GetFileName(file))) zip.CreateEntryFromFile(file, $"{part}/{Path.GetFileName(file)}");
        }
        File.Move(temporary, target, overwrite: true);
        return 0;
    });

    /// <exception cref="IOException">Das ist keine brauchbare Sicherung.</exception>
    public static BackupContents Inspect(string path) => Guard(() => Describe(Read(path)));

    /// <summary>Merkt eine Sicherung für den nächsten Start vor. Im laufenden Betrieb würde der Client sie gleich wieder überschreiben.</summary>
    /// <exception cref="IOException">Das ist keine brauchbare Sicherung.</exception>
    public static void Stage(string path, string folder) => Guard(() =>
    {
        Read(path);
        Directory.CreateDirectory(folder);
        File.Copy(path, Path.Combine(folder, Staged), overwrite: true);
        return 0;
    });

    /// <summary>Übernimmt eine vorgemerkte Sicherung. Was vorher da war, landet im Ordner "sicherungen".</summary>
    /// <returns>Meldung für den Nutzer, null, wenn nichts vorgemerkt war.</returns>
    public static string? ApplyStaged(string folder)
    {
        var staged = Path.Combine(folder, Staged);
        if (!File.Exists(staged)) return null;
        try
        {
            return Guard(() =>
            {
                var files = Read(staged);
                var previous = Path.Combine(folder, "sicherungen", $"vor-dem-einlesen-{DateTime.Now:yyyy-MM-dd-HHmmss}.zip");
                Create(folder, previous);
                var settings = Merge(files, folder);
                foreach (var (name, content) in files)
                {
                    var target = Path.Combine([folder, .. name.Split('/')]);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.WriteAllBytes(target + ".neu", name == Settings ? JsonSerializer.SerializeToUtf8Bytes(settings, new JsonSerializerOptions { WriteIndented = true }) : content);
                    File.Move(target + ".neu", target, overwrite: true);
                }
                return T("Die Sicherung ist eingelesen. Dein bisheriger Stand liegt in {0}.", previous);
            });
        }
        catch (IOException ex) { return T("Die Sicherung wurde nicht vollständig eingelesen: {0}", ex.Message); }
        finally
        {
            // Sonst käme dieselbe Meldung bei jedem Start.
            try { File.Delete(staged); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static Dictionary<string, byte[]> Read(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        if (zip.Entries.Count > MaxFiles) throw new InvalidDataException(T("Die Datei enthält zu viele Einträge."));
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var total = 0L;
        foreach (var entry in zip.Entries)
        {
            // Unbekanntes stammt vielleicht aus einer neueren Version und wird übergangen.
            var isKnown = entry.FullName is Settings or Bookmarks or Whitelist || (entry.FullName.Split('/') is [Themes or Scripts, var name] && IsSafeName(name));
            if (!isKnown) continue;
            using var stream = entry.Open();
            var content = new MemoryStream();
            var buffer = new byte[81920];
            // Selbst zählen, die Größenangabe in der Datei kann falsch sein.
            for (int count; (count = stream.Read(buffer)) > 0;)
            {
                content.Write(buffer, 0, count);
                if (content.Length > MaxFileSize || (total += count) > MaxTotalSize) throw new InvalidDataException(T("Die Datei ist zu groß."));
            }
            files[entry.FullName] = content.ToArray();
        }
        if (!files.TryGetValue(Settings, out var settings) || JsonNode.Parse(settings) is not JsonObject) throw new InvalidDataException(T("Das ist keine Sicherung dieses Clients."));
        return files;
    }

    private static BackupContents Describe(Dictionary<string, byte[]> files)
    {
        var settings = (JsonObject)JsonNode.Parse(files[Settings])!;
        var networks = settings["Networks"] as JsonArray;
        return new(networks?.Count ?? 0, Names(files, Themes), Names(files, Scripts), files.ContainsKey(Bookmarks), files.ContainsKey(Whitelist))
        {
            Commands = Commands(settings),
        };
    }

    private static List<string> Commands(JsonObject settings)
    {
        var result = new List<string>();
        foreach (var shortcut in Objects(settings["CommandShortcuts"]))
            if (String(shortcut, "Command") is { Length: > 0 } command)
                result.Add($"{String(shortcut, "Keys")}: {CommandShortcut.Normalize(command)}");

        // Ganz alte Einstellungen bestehen aus einem einzigen Netz ohne Liste.
        var networks = Objects(settings["Networks"]).ToList();
        if (networks.Count == 0) networks.Add(settings);
        foreach (var network in networks)
        {
            var name = String(network, "Name") is { Length: > 0 } known ? known : String(network, "Host");
            foreach (var rule in Objects(network["Rules"]))
            {
                if (rule["Enabled"] is JsonValue enabled && enabled.TryGetValue<bool>(out var on) && !on) continue;
                var (target, text) = (String(rule, "Target"), String(rule, "Text"));
                if (target.Length > 0)
                {
                    // Ein fest eingetragenes Passwort soll nicht auf dem Bildschirm stehen.
                    if (!text.Contains("$passwort") && text.Split(' ', 2) is [var first, _]) text = first + " …";
                    text = T("Nachricht an {0}: {1}", target, text);
                }
                if (text.Length > 0) result.Add($"{name}: {text}");
            }
        }
        // Steuer- und Richtungszeichen könnten einen Befehl anders aussehen lassen, als er ist.
        return [.. result.Select(line => string.Concat(line.Select(c => char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format ? ' ' : c)))];

        static IEnumerable<JsonObject> Objects(JsonNode? node) => (node as JsonArray)?.OfType<JsonObject>() ?? [];

        static string String(JsonObject source, string name) => source[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : "";
    }

    private static List<string> Names(Dictionary<string, byte[]> files, string part) =>
        [.. files.Keys.Where(k => k.StartsWith(part + "/", StringComparison.OrdinalIgnoreCase)).Select(k => k[(part.Length + 1)..]).Order(StringComparer.OrdinalIgnoreCase)];

    private static JsonObject Merge(Dictionary<string, byte[]> files, string folder)
    {
        var settings = (JsonObject)JsonNode.Parse(files[Settings])!;
        JsonObject? current = null;
        try { current = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, Settings))) as JsonObject; }
        catch (Exception ex) when (ex is IOException or JsonException) { }

        foreach (var name in LocalSettings)
        {
            settings.Remove(name);
            if (current?[name] is { } value) settings[name] = value.DeepClone();
        }

        // Skripte, die nur hier liegen, dürfen durch die Sicherung nicht plötzlich eingeschaltet sein.
        var included = Names(files, Scripts);
        var disabled = Strings(settings).Concat(Strings(current).Where(s => !included.Contains(s, StringComparer.OrdinalIgnoreCase))).Distinct();
        settings["DisabledScripts"] = new JsonArray([.. disabled.Select(s => (JsonNode)s)]);
        return settings;

        static IEnumerable<string> Strings(JsonObject? source) =>
            (source?["DisabledScripts"] as JsonArray)?.OfType<JsonValue>().Select(v => v.TryGetValue<string>(out var s) ? s : "").Where(s => s.Length > 0).ToList() ?? [];
    }

    /// <summary>Nur einfache Dateinamen, damit nichts außerhalb des Einstellungsordners landet.</summary>
    private static bool IsSafeName(string name) => name.Length is > 0 and <= 120 && name[0] != '.' && !name.EndsWith('.') && !name.EndsWith(' ')
        && !name.Any(c => char.IsControl(c) || "/\\:*?\"<>|".Contains(c));

    private static T Guard<T>(Func<T> action)
    {
        try { return action(); }
        catch (JsonException ex) { throw new IOException(Texts.T("Die Einstellungen darin sind beschädigt."), ex); }
        catch (Exception ex) when (ex is InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { throw new IOException(ex.Message, ex); }
    }
}

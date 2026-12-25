using System.Text.Json;

namespace IrcClient.Core;

/// <param name="Server">Name des Servers.</param>
public sealed record SharedUpload(DateTime Time, string Server, string Link, string? DeleteLink);

/// <summary>
/// Eingerichtete Server als .sxcu-Dateien in einem Ordner und das zuletzt Hochgeladene.
/// Die Dateien enthalten oft Schlüssel, deshalb kommen sie nicht in Sicherungen.
/// </summary>
public sealed class UploadServers(string folder)
{
    private const int MaxHistory = 200;
    private string HistoryPath => Path.Combine(folder, "hochgeladen.json");

    /// <summary>Dateiname ohne Endung und Server. Unlesbare Dateien fehlen.</summary>
    public IReadOnlyList<(string Id, UploadServer Server)> Load()
    {
        var result = new List<(string, UploadServer)>();
        if (!Directory.Exists(folder)) return result;
        try
        {
            foreach (var path in Directory.EnumerateFiles(folder, "*" + UploadServer.Extension).Order(StringComparer.OrdinalIgnoreCase))
            {
                try { result.Add((Path.GetFileNameWithoutExtension(path), UploadServer.Parse(File.ReadAllText(path)))); }
                catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return result;
    }

    /// <summary>Vorlage für dpaste.com, ein Dienst für Texte ohne Konto. Die Texte verfallen nach 30 Tagen.</summary>
    public const string Dpaste = """
        {
          "Version": "17.0.0",
          "Name": "dpaste.com",
          "DestinationType": "TextUploader",
          "RequestMethod": "POST",
          "RequestURL": "https://dpaste.com/api/v2/",
          "Body": "FormURLEncoded",
          "Arguments": { "content": "{input}", "syntax": "{syntax}", "expiry_days": "30" },
          "URL": "{response}"
        }
        """;

    /// <returns>Kennung des Servers.</returns>
    /// <exception cref="IOException">Schreiben geht nicht.</exception>
    public string AddDpaste()
    {
        const string id = "dpaste-com-server";
        try { Write(Path.Combine(folder, id + UploadServer.Extension), Dpaste); }
        catch (UnauthorizedAccessException ex) { throw new IOException(ex.Message, ex); }
        return id;
    }

    /// <summary>Der gewählte Server für Bilder oder Texte, sonst der erste passende.</summary>
    public (string Id, UploadServer Server)? Find(string id, bool forText)
    {
        var all = Load().Where(s => forText ? s.Server.TakesText : s.Server.TakesImages).ToList();
        return all.Count == 0 ? null : all.FirstOrDefault(s => s.Id == id, all[0]);
    }

    /// <summary>Übernimmt eine Datei in den Ordner. Eine mit gleichem Namen wird ersetzt.</summary>
    /// <returns>Kennung des Servers.</returns>
    /// <exception cref="FormatException">Die Datei ist unbrauchbar.</exception>
    /// <exception cref="IOException">Lesen oder Schreiben geht nicht.</exception>
    public string Add(string path)
    {
        try
        {
            if (new FileInfo(path).Length > 1024 * 1024) throw new FormatException(T("Die Datei ist zu groß."));
            var text = File.ReadAllText(path);
            var server = UploadServer.Parse(text);
            var id = string.Concat(server.Name.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '-')).Trim('-');
            if (id.Length == 0) id = "server";
            id += "-server"; // Namen wie CON sind unter Windows reserviert.
            Write(Path.Combine(folder, id + UploadServer.Extension), text);
            return id;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or ArgumentException or NotSupportedException) { throw new IOException(ex.Message, ex); }
    }

    /// <exception cref="IOException">Löschen geht nicht.</exception>
    public void Remove(string id)
    {
        try { File.Delete(Path.Combine(folder, id + UploadServer.Extension)); }
        catch (UnauthorizedAccessException ex) { throw new IOException(ex.Message, ex); }
    }

    /// <summary>Neueste zuerst.</summary>
    public IReadOnlyList<SharedUpload> History()
    {
        try { return JsonSerializer.Deserialize<List<SharedUpload>>(File.ReadAllText(HistoryPath)) ?? []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    /// <summary>Merkt sich Hochgeladenes, damit es sich später wieder löschen lässt.</summary>
    public void Remember(SharedUpload upload) => SaveHistory([upload, .. History().Take(MaxHistory - 1)]);

    public void Forget(SharedUpload upload) => SaveHistory([.. History().Where(u => u != upload)]);

    private void SaveHistory(List<SharedUpload> uploads)
    {
        try { Write(HistoryPath, JsonSerializer.Serialize(uploads)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // Geteilt ist es trotzdem.
    }

    private void Write(string path, string text)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(path + ".neu", text);
        File.Move(path + ".neu", path, overwrite: true);
    }
}

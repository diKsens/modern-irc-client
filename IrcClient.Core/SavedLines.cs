using System.Text.Json;

namespace IrcClient.Core;

/// <param name="Text">Die Zeile, wie sie auch im Log steht.</param>
/// <param name="Unread">Neue Nachrichten hinter diesem Eintrag des Posteingangs.</param>
/// <param name="First">Zeit der ersten ungelesenen davon, sonst null.</param>
/// <param name="IsPrivate">Steht für einen ganzen privaten Chat.</param>
/// <param name="IsEncrypted">Kam verschlüsselt an. Der Text ist leer, wenn er nicht gespeichert werden darf.</param>
public sealed record SavedLine(string Network, string Window, DateTime Time, string Text, int Unread = 0, DateTime? First = null, bool IsPrivate = false, bool IsEncrypted = false)
{
    public static SavedLine From(Conversation conversation, ChatLine line) => new(conversation.Session.Status.Name, conversation.Name, line.Time, ChatLog.Format(line));
}

/// <summary>Eine Liste gemerkter Nachrichten, neueste zuerst, für Lesezeichen und Erwähnungen.</summary>
/// <param name="path">Die Datei dazu, null für eine Liste nur für diese Sitzung.</param>
public sealed class SavedLines(string? path, int limit)
{
    private List<SavedLine> _items = Load(path);

    public IReadOnlyList<SavedLine> Items => _items;

    /// <summary>Die Datei wurde von außen ersetzt, zum Beispiel beim Abgleich mit dem Bouncer.</summary>
    public void Reload()
    {
        _items = Load(path);
        Changed?.Invoke();
    }

    /// <summary>Die Liste hat sich geändert.</summary>
    public event Action? Changed;

    /// <returns>Fehlermeldung, wenn die Datei nicht geschrieben werden kann.</returns>
    public string? Add(SavedLine line)
    {
        if (_items.Contains(line)) return null;
        _items = [.. _items.Prepend(line).OrderByDescending(l => l.Time).Take(limit)];
        return Save();
    }

    /// <summary>Entfernt den Eintrag, auch wenn er inzwischen als gelesen gilt.</summary>
    public string? Remove(SavedLine line)
    {
        var index = _items.FindIndex(l => (l.Network, l.Window, l.Time, l.Text) == (line.Network, line.Window, line.Time, line.Text));
        if (index < 0) return null;
        _items.RemoveAt(index);
        return Save();
    }

    /// <summary>Ändert Einträge. Wird nichts anders, bleibt auch die Datei unberührt.</summary>
    public string? Update(Func<SavedLine, SavedLine> change)
    {
        var updated = _items.Select(change).ToList();
        if (updated.SequenceEqual(_items)) return null;
        _items = updated;
        return Save();
    }

    public string? Clear()
    {
        _items = [];
        return Save();
    }

    private static List<SavedLine> Load(string? path)
    {
        if (path is null || !File.Exists(path)) return [];
        try { return JsonSerializer.Deserialize<List<SavedLine>>(File.ReadAllText(path)) ?? []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
        catch (JsonException)
        {
            // Beschädigte Datei aufheben, statt sie beim nächsten Speichern zu überschreiben.
            try { File.Move(path, path + ".defekt", overwrite: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return [];
        }
    }

    private string? Save()
    {
        Changed?.Invoke();
        if (path is null) return null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path + ".neu", JsonSerializer.Serialize(_items));
            File.Move(path + ".neu", path, overwrite: true);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ex.Message; }
    }
}

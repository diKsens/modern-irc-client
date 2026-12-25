namespace IrcClient.Core;

/// <summary>Ein Channel oder privater Chat, wiedererkennbar auch nach einem Neustart.</summary>
/// <param name="Host">Netz, klein geschrieben.</param>
/// <param name="Name">Name in der Vergleichsform des Servers, siehe <see cref="ServerFeatures.Fold"/>.</param>
public sealed record ChatRef(string Host, int Port, string Name)
{
    public static ChatRef Of(string host, int port, string foldedName) => new(host.ToLowerInvariant(), port, foldedName);
}

public sealed class ChatFolder
{
    public string Name { get; set; } = "";
    public bool Collapsed { get; set; }
    public List<ChatRef> Chats { get; set; } = [];
}

public enum ChatSectionKind { Pinned, Folder, Rest }

/// <summary>Ein Abschnitt der Chatliste mit den gerade offenen Chats darin.</summary>
/// <param name="Folder">Nur bei <see cref="ChatSectionKind.Folder"/>.</param>
public sealed record ChatSection<T>(ChatSectionKind Kind, ChatFolder? Folder, IReadOnlyList<T> Chats);

/// <summary>
/// Ordner und angeheftete Chats über alle Netze hinweg. Die Reihenfolge der Listen ist die angezeigte.
/// Geschlossene Chats bleiben eingetragen und stehen beim nächsten Betreten wieder an ihrem Platz.
/// </summary>
public sealed class ChatFolders
{
    public const int MaxNameLength = 40;

    /// <summary>Ob die Chatliste Ordner zeigt. Sonst ist sie nach Netzen sortiert.</summary>
    public bool Enabled { get; set; }
    public bool PinnedCollapsed { get; set; }
    public List<ChatRef> Pinned { get; set; } = [];
    public List<ChatFolder> Folders { get; set; } = [];

    public bool IsPinned(ChatRef chat) => Pinned.Contains(chat);

    public ChatFolder? FolderOf(ChatRef chat) => Folders.FirstOrDefault(f => f.Chats.Contains(chat));

    /// <summary>Anheften lässt den Ordner stehen, damit der Chat nach dem Lösen dorthin zurückkehrt.</summary>
    public void TogglePin(ChatRef chat)
    {
        if (!Pinned.Remove(chat)) Pinned.Add(chat);
    }

    /// <param name="folder">Ziel, null nimmt den Chat aus seinem Ordner. Ein Chat liegt höchstens in einem.</param>
    public void Put(ChatRef chat, ChatFolder? folder)
    {
        if (folder is not null && folder.Chats.Contains(chat)) return;
        foreach (var other in Folders) other.Chats.Remove(chat);
        folder?.Chats.Add(chat);
    }

    /// <summary>Legt einen Ordner an. Gibt es den Namen schon, kommt der vorhandene zurück.</summary>
    /// <returns>null bei leerem Namen.</returns>
    public ChatFolder? Add(string name)
    {
        name = Clean(name);
        if (name.Length == 0) return null;
        if (Find(name) is { } existing) return existing;
        var folder = new ChatFolder { Name = name };
        Folders.Add(folder);
        return folder;
    }

    /// <returns>false, wenn der Name leer ist oder einem anderen Ordner gehört.</returns>
    public bool Rename(ChatFolder folder, string name)
    {
        name = Clean(name);
        if (name.Length == 0 || (Find(name) is { } other && other != folder)) return false;
        folder.Name = name;
        return true;
    }

    public void Move(ChatFolder folder, int step)
    {
        var from = Folders.IndexOf(folder);
        var to = from + step;
        if (from < 0 || to < 0 || to >= Folders.Count) return;
        (Folders[from], Folders[to]) = (Folders[to], Folders[from]);
    }

    /// <summary>Tauscht mit dem nächsten sichtbaren Nachbarn. Geschlossene Chats zählen dabei nicht.</summary>
    public static void Move(List<ChatRef> list, ChatRef chat, int step, Func<ChatRef, bool> isShown)
    {
        var from = list.IndexOf(chat);
        if (from < 0 || step == 0) return;
        var direction = Math.Sign(step);
        for (var to = from + direction; to >= 0 && to < list.Count; to += direction)
        {
            if (!isShown(list[to])) continue;
            (list[from], list[to]) = (list[to], list[from]);
            return;
        }
    }

    /// <summary>Nach Name ohne Rücksicht auf das Zeichen vor dem Channelnamen.</summary>
    public static void SortByName(List<ChatRef> list)
    {
        var sorted = list.OrderBy(c => c.Name.TrimStart('#', '&', '+', '!', '='), StringComparer.OrdinalIgnoreCase).ThenBy(c => c.Host, StringComparer.Ordinal).ToList();
        list.Clear();
        list.AddRange(sorted);
    }

    /// <summary>Folgt einem privaten Chat, dessen Gegenüber den Nick gewechselt hat.</summary>
    public bool Renamed(ChatRef old, ChatRef now)
    {
        var changed = false;
        foreach (var list in Folders.Select(f => f.Chats).Prepend(Pinned))
        {
            var index = list.IndexOf(old);
            if (index < 0 || old == now) continue;
            if (list.Contains(now)) list.RemoveAt(index);
            else list[index] = now;
            changed = true;
        }
        return changed;
    }

    /// <summary>Verteilt die offenen Chats auf Angeheftet, die Ordner und den Rest. Jeder steht genau einmal da.</summary>
    /// <param name="refOf">null für Chats, die sich nicht einordnen lassen, etwa den Serverstatus.</param>
    public IReadOnlyList<ChatSection<T>> Arrange<T>(IReadOnlyList<T> chats, Func<T, ChatRef?> refOf) where T : class
    {
        var open = new Dictionary<ChatRef, T>();
        foreach (var chat in chats)
            if (refOf(chat) is { } key) open.TryAdd(key, chat);

        var placed = new HashSet<T>();
        List<T> Take(IEnumerable<ChatRef> refs)
        {
            var found = new List<T>();
            foreach (var key in refs)
                if (open.TryGetValue(key, out var chat) && placed.Add(chat)) found.Add(chat);
            return found;
        }

        var sections = new List<ChatSection<T>>();
        if (Take(Pinned) is { Count: > 0 } pinned) sections.Add(new(ChatSectionKind.Pinned, null, pinned));
        // Leere Ordner bleiben sichtbar, sonst wirkt ein neuer Ordner verschwunden.
        sections.AddRange(Folders.Select(f => new ChatSection<T>(ChatSectionKind.Folder, f, Take(f.Chats))));
        sections.Add(new(ChatSectionKind.Rest, null, [.. chats.Where(c => !placed.Contains(c))]));
        return sections;
    }

    private ChatFolder? Find(string name) => Folders.FirstOrDefault(f => f.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase));

    private static string Clean(string name)
    {
        name = new string([.. name.Where(c => !char.IsControl(c))]).Trim();
        return name.Length > MaxNameLength ? name[..MaxNameLength].TrimEnd() : name;
    }
}

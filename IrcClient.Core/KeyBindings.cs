namespace IrcClient.Core;

/// <summary>Eine Taste mit ihren Zusatztasten, gespeichert als zum Beispiel <c>Ctrl+Shift+K</c>.</summary>
/// <param name="Key">Name der Taste, wie ihn die Oberfläche meldet: <c>K</c>, <c>F5</c>, <c>Number1</c>, <c>Up</c> oder eine Nummer wie <c>188</c>.</param>
public sealed record KeyChord(bool Ctrl, bool Alt, bool Shift, string Key)
{
    public static KeyChord? Parse(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        var parts = text.Split('+');
        var key = parts[^1];
        var modifiers = parts[..^1];
        return key.Length == 0 || modifiers.Any(m => m is not ("Ctrl" or "Alt" or "Shift")) ? null
            : new(modifiers.Contains("Ctrl"), modifiers.Contains("Alt"), modifiers.Contains("Shift"), key);
    }

    public override string ToString() => (Ctrl ? "Ctrl+" : "") + (Alt ? "Alt+" : "") + (Shift ? "Shift+" : "") + Key;

    /// <summary>So steht das Kürzel in Menüs und Hinweisen.</summary>
    public string Display => (Ctrl ? T("Strg") + "+" : "") + (Alt ? "Alt+" : "") + (Shift ? T("Umschalt") + "+" : "") + KeyName;

    private string KeyName => Key switch
    {
        "Up" => T("Hoch"),
        "Down" => T("Runter"),
        "Left" => T("Links"),
        "Right" => T("Rechts"),
        "Space" => T("Leertaste"),
        "PageUp" => T("Bild auf"),
        "PageDown" => T("Bild ab"),
        "Home" => T("Pos1"),
        "End" => T("Ende"),
        "Insert" => T("Einfg"),
        "Delete" => T("Entf"),
        "Back" => T("Rücktaste"),
        // Diese Tasten liegen auf allen Tastaturen gleich, die übrigen Satzzeichen nicht.
        "187" => "+",
        "188" => ",",
        "189" => "-",
        "190" => ".",
        _ when Key.StartsWith("Number", StringComparison.Ordinal) && Key.Length == 7 => Key[6..],
        _ when Key.StartsWith("NumberPad", StringComparison.Ordinal) => T("Ziffernblock {0}", Key[9..]),
        _ when Key.All(char.IsAsciiDigit) => T("Taste {0}", Key),
        _ => Key,
    };

    /// <returns>Warum das Kürzel nicht geht, sonst null.</returns>
    public string? Problem()
    {
        if (Key is "Enter" or "Tab" or "Escape") return T("Enter, Tab und Esc sind fest belegt.");
        var isFunctionKey = Key.Length is 2 or 3 && Key[0] == 'F' && int.TryParse(Key[1..], out _);
        if (!Ctrl && !Alt && !isFunctionKey) return T("Nimm Strg, Alt oder eine F-Taste dazu, sonst ließe sich nicht mehr normal tippen.");
        // Windows meldet AltGr als Strg+Alt.
        if (Ctrl && Alt) return T("Strg+Alt ist auf vielen Tastaturen AltGr und bleibt deshalb frei.");
        if (Ctrl && Key is "A" or "C" or "V" or "X" or "Y" or "Z" or "Insert") return T("Das gehört zum Kopieren, Einfügen und Rückgängigmachen.");
        if (!Alt && Key is "Up" or "Down" or "Left" or "Right" or "Home" or "End" or "Back" or "Delete" or "Insert")
            return T("Diese Taste bewegt oder löscht im Eingabefeld. Nimm Alt dazu.");
        if (Alt && Key == "F4") return T("Alt+F4 schließt das Fenster.");
        return null;
    }
}

/// <summary>Wo ein Kürzel wirkt.</summary>
public enum ShortcutScope
{
    /// <summary>Überall im Hauptfenster.</summary>
    App,
    /// <summary>Im Eingabefeld eines Chats, auch in eigenen Fenstern.</summary>
    Chat,
}

/// <summary>Etwas, das der Client auf Tastendruck tun kann.</summary>
/// <param name="Id">Steht in den Einstellungen und darf sich nicht ändern.</param>
/// <param name="DefaultKeys">Leer heißt ab Werk ohne Kürzel.</param>
public sealed record ShortcutAction(string Id, string DefaultKeys, ShortcutScope Scope, Func<string> Name)
{
    public string Title => Name();
}

/// <summary>Ein eigenes Kürzel für einen Befehl oder einen Alias aus einem Skript.</summary>
public sealed class CommandShortcut
{
    public string Keys { get; set; } = "";
    public string Command { get; set; } = "";

    /// <summary>Ohne Schrägstrich ginge der Text als Nachricht in den Chat, das soll ein Tastendruck nie tun.</summary>
    public static string Normalize(string command)
    {
        command = command.Trim();
        return command.Length == 0 || command.StartsWith('/') && !command.StartsWith("//", StringComparison.Ordinal) ? command : "/" + command.TrimStart('/');
    }
}

/// <summary>Welche Taste was auslöst. Gespeichert wird nur, was von den Vorgaben abweicht.</summary>
public sealed class KeyBindings
{
    public const string Jump = "quick.jump", History = "quick.history", Inbox = "quick.inbox", Bookmarks = "quick.bookmarks",
        Connect = "app.connect", ChannelList = "app.channels", Settings = "app.settings", Scripts = "app.scripts",
        Sidebar = "view.sidebar", Users = "view.users", Gallery = "view.gallery", PreviousChat = "chat.previous", NextChat = "chat.next",
        Emoji = "input.emoji", ShareText = "input.sharetext",
        Bold = "text.bold", Italic = "text.italic", Underline = "text.underline", Color = "text.color", EndFormat = "text.reset";

    public static IReadOnlyList<ShortcutAction> Actions { get; } =
    [
        new(Jump, "Ctrl+K", ShortcutScope.App, () => T("Schnellzugriff")),
        new(History, "Ctrl+F", ShortcutScope.App, () => T("Verlauf durchsuchen")),
        new(Inbox, "", ShortcutScope.App, () => T("Posteingang")),
        new(Bookmarks, "", ShortcutScope.App, () => T("Lesezeichen")),
        new(PreviousChat, "Alt+Up", ShortcutScope.Chat, () => T("Vorheriger Chat")),
        new(NextChat, "Alt+Down", ShortcutScope.Chat, () => T("Nächster Chat")),
        new(Connect, "", ShortcutScope.App, () => T("Mit einem Netz verbinden")),
        new(ChannelList, "", ShortcutScope.App, () => T("Channels des Netzes durchsuchen")),
        new(Settings, "", ShortcutScope.App, () => T("Einstellungen")),
        new(Scripts, "", ShortcutScope.App, () => T("Skripte")),
        new(Sidebar, "", ShortcutScope.App, () => T("Chatliste ein- oder ausblenden")),
        new(Users, "", ShortcutScope.App, () => T("Nutzerliste ein- oder ausblenden")),
        new(Gallery, "", ShortcutScope.App, () => T("Medienübersicht")),
        new(Emoji, "", ShortcutScope.Chat, () => T("Emoji einfügen")),
        new(ShareText, "", ShortcutScope.Chat, () => T("Text als Link teilen")),
        new(Bold, "Ctrl+B", ShortcutScope.Chat, () => T("Fett")),
        new(Italic, "Ctrl+I", ShortcutScope.Chat, () => T("Kursiv")),
        new(Underline, "Ctrl+U", ShortcutScope.Chat, () => T("Unterstrichen")),
        new(Color, "Ctrl+Shift+K", ShortcutScope.Chat, () => T("Farbe")),
        new(EndFormat, "Ctrl+O", ShortcutScope.Chat, () => T("Format beenden")),
    ];

    private readonly Dictionary<string, string> _overrides;
    private readonly List<CommandShortcut> _commands;

    /// <summary>Arbeitet auf Kopien, so lässt sich eine Änderung im Dialog verwerfen.</summary>
    public KeyBindings(IReadOnlyDictionary<string, string>? overrides = null, IEnumerable<CommandShortcut>? commands = null)
    {
        _overrides = overrides is null ? [] : new(overrides);
        _commands = [.. (commands ?? []).Select(c => new CommandShortcut { Keys = c.Keys, Command = c.Command })];
    }

    public IReadOnlyDictionary<string, string> Overrides => _overrides;
    public IReadOnlyList<CommandShortcut> Commands => _commands;

    public KeyChord? Chord(string id)
    {
        if (_overrides.TryGetValue(id, out var keys)) return KeyChord.Parse(keys);
        var chord = KeyChord.Parse(Actions.First(a => a.Id == id).DefaultKeys);
        // Eine eigene Belegung geht vor, auch wenn die Vorgabe erst mit einem Update dazukommt.
        if (chord is null) return null;
        var text = chord.ToString();
        return _overrides.ContainsValue(text) || _commands.Any(c => c.Keys == text) ? null : chord;
    }

    /// <summary>Der Text eines Menüpunkts oder Hinweises mit dem eingestellten Kürzel.</summary>
    public string Hint(string text, string id) => Chord(id) is { } chord ? $"{text} ({chord.Display})" : text;

    public ShortcutAction? FindAction(KeyChord chord) => Actions.FirstOrDefault(a => Chord(a.Id) == chord);

    public string? FindCommand(KeyChord chord)
    {
        var keys = chord.ToString();
        return _commands.FirstOrDefault(c => c.Keys == keys && c.Command.Length > 0)?.Command;
    }

    /// <summary>Belegt eine Aktion neu, null nimmt ihr das Kürzel.</summary>
    /// <returns>Wer das Kürzel dafür verliert.</returns>
    public IReadOnlyList<string> Assign(string id, KeyChord? chord)
    {
        var lost = chord is null ? [] : Free(chord, id, null);
        Store(id, chord?.ToString() ?? "");
        return lost;
    }

    public void Reset(string id)
    {
        _overrides.Remove(id);
        if (KeyChord.Parse(Actions.First(a => a.Id == id).DefaultKeys) is { } chord) Free(chord, id, null);
        _overrides.Remove(id);
    }

    public void ResetAll() => _overrides.Clear();

    public CommandShortcut AddCommand()
    {
        var added = new CommandShortcut();
        _commands.Add(added);
        return added;
    }

    public void RemoveCommand(CommandShortcut command) => _commands.Remove(command);

    /// <returns>Wer das Kürzel dafür verliert.</returns>
    public IReadOnlyList<string> Assign(CommandShortcut command, KeyChord? chord)
    {
        var lost = chord is null ? [] : Free(chord, null, command);
        command.Keys = chord?.ToString() ?? "";
        return lost;
    }

    private List<string> Free(KeyChord chord, string? action, CommandShortcut? command)
    {
        var lost = new List<string>();
        var keys = chord.ToString();
        foreach (var other in Actions.Where(a => a.Id != action && Chord(a.Id) == chord).ToList())
        {
            Store(other.Id, "");
            lost.Add(other.Title);
        }
        foreach (var other in _commands.Where(c => c != command && c.Keys == keys))
        {
            other.Keys = "";
            lost.Add(CommandShortcut.Normalize(other.Command));
        }
        return lost;
    }

    private void Store(string id, string keys)
    {
        if (Actions.First(a => a.Id == id).DefaultKeys == keys) _overrides.Remove(id);
        else _overrides[id] = keys;
    }
}

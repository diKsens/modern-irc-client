using System.Text.Json;
using System.Text.Json.Serialization;

namespace IrcClient;

/// <summary>Ein gespeichertes Netz. Passwörter stehen nie in dieser Datei, höchstens im Passwortspeicher des Systems.</summary>
public sealed class NetworkSettings
{
    public string Name { get; set; } = "";
    public string Host { get; set; } = "";
    public int Port { get; set; } = 6697;
    public bool UseTls { get; set; } = true;
    public string Nick { get; set; } = "";
    public string Channels { get; set; } = "";
    /// <summary>Name des Benutzerkontos, leer für den Nick.</summary>
    public string Account { get; set; } = "";
    public bool UseSasl { get; set; } = true;
    /// <summary>Weist sich beim Verbinden mit <see cref="Certificate"/> aus.</summary>
    public bool UseCertificate { get; set; }
    /// <summary>Dateiname unter <see cref="AppSettings.CertificateFolder"/>. Bleibt beim Abschalten erhalten, damit der Fingerabdruck gleich bleibt.</summary>
    public string Certificate { get; set; } = "";

    [JsonIgnore]
    public string CertificatePath => Certificate.Length > 0 ? Path.Combine(AppSettings.CertificateFolder, Path.GetFileName(Certificate)) : "";
    /// <summary>Was nach dem Verbinden geschieht. Fehlt nur in Einstellungen aus der Zeit vor den Regeln, siehe <see cref="AddRules"/>.</summary>
    public List<ConnectRule>? Rules { get; set; }
    /// <summary>Früherer Schalter für NickServ, wird nur noch für alte Einstellungen gelesen.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? AllowNickServ { get; set; }
    /// <summary>Unter diesem Namen liegen die Passwörter im <see cref="PasswordVault"/>, leer heißt nicht gespeichert.</summary>
    public string PasswordId { get; set; } = "";
    public bool AutoConnect { get; set; }
    public List<string> Friends { get; set; } = [];
    /// <summary>Fenster, die anders als üblich benachrichtigen.</summary>
    public Dictionary<string, AttentionLevel> Attention { get; set; } = [];
    /// <summary>Private Notizen zu Nicks.</summary>
    public Dictionary<string, string> Notes { get; set; } = [];
    /// <summary>Automatischer Schutz für Channels, in denen der Nutzer Operator ist.</summary>
    public Dictionary<string, ChannelGuard> Guards { get; set; } = [];

    /// <returns>Was an dem Nick nicht geht, sonst null.</returns>
    public static string? CheckNick(string nick) => nick.Length == 0 ? T("Gib einen Nick ein.") : nick.Any(char.IsWhiteSpace) || char.IsDigit(nick[0]) || nick[0] is '-' or ':' or '#'
        ? T("Der Nick darf keine Leerzeichen enthalten und nicht mit Ziffer, - : oder # beginnen.") : null;

    /// <summary>
    /// Bei einem Bouncer unterscheidet erst "nutzer/netz" die Einträge, die alle dieselbe Adresse haben.
    /// </summary>
    /// <returns>"nutzer/netz" aus Konto oder Serverpasswort, sonst leer.</returns>
    public static string BouncerLogin(string account, string? serverPassword = null)
    {
        var login = account.Contains('/') ? account : serverPassword?.Split(':')[0] ?? "";
        return login.Contains('/') ? login.Split('@')[0].ToLowerInvariant() : "";
    }

    /// <summary>Kopiert über JSON, damit kein neues Feld vergessen wird.</summary>
    public NetworkSettings Copy() => JsonSerializer.Deserialize<NetworkSettings>(JsonSerializer.Serialize(this))!;

    /// <summary>Ohne SASL ging das Passwort früher immer an NickServ, mit SASL nur nach Erlaubnis.</summary>
    public void AddRules()
    {
        Rules ??= AllowNickServ == true || !UseSasl ? [ConnectRule.NickServ] : [];
        AllowNickServ = null;
    }

    /// <summary>Holt dazu die gespeicherten Passwörter. Geht das nicht, verbindet der Client ohne sie und nennt den Grund.</summary>
    public async Task<(IrcSessionOptions Options, string? Problem)> LoadOptionsAsync()
    {
        if (PasswordId.Length == 0) return (ToOptions(), null);
        try
        {
            var saved = await Task.Run(() => SavedPasswords.Load(PasswordId));
            return saved.Refuse(Host, UseTls) is { } reason ? (ToOptions(), reason) : (ToOptions(saved.Server, saved.Account), null);
        }
        catch (IOException ex) { return (ToOptions(), ex.Message); }
    }

    public IrcSessionOptions ToOptions(string? serverPassword = null, string? accountPassword = null) => new(Host, Port, UseTls, Nick)
    {
        Channels = Channels.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries).Select(c => "#&+!".Contains(c[0]) ? c : "#" + c).ToList(),
        Friends = [.. Friends],
        ServerPassword = serverPassword,
        ClientCertificate = UseCertificate ? CertificatePath : "",
        AccountPassword = accountPassword,
        Account = Account,
        UseSasl = UseSasl,
        Rules = [.. Rules ?? []],
    };
}

public sealed class AppSettings
{
    public static string Folder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "ModernIrcClient");
    private static readonly string FilePath = Path.Combine(Folder, "settings.json");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Client-Zertifikate mit ihren Schlüsseln, kommen nicht in Sicherungen.</summary>
    public static string CertificateFolder { get; } = Path.Combine(Folder, "zertifikate");
    public static string ScriptFolder { get; } = Path.Combine(Folder, "scripts");
    public static string ThemeFolder { get; } = Path.Combine(Folder, "themes");
    public static string LogFolder { get; } = Path.Combine(Folder, "logs");
    /// <summary>Server, die nur noch verschlüsselt erreicht werden wollen.</summary>
    public static StsPolicies StrictTransport { get; } = new(Path.Combine(Folder, "sts.json"));
    public static string BookmarksPath { get; } = Path.Combine(Folder, "lesezeichen.json");
    public static string WhitelistPath { get; } = Path.Combine(Folder, PreviewWhitelist.FileName);
    public static string KeyPath { get; } = Path.Combine(Folder, "schluessel.json");
    /// <summary>Upload-Server mit ihren Schlüsseln, kommt nicht in Sicherungen.</summary>
    public static string UploadServerFolder { get; } = Path.Combine(Folder, "upload-server");
    public static string MentionsPath { get; } = Path.Combine(Folder, "erwaehnungen.json");

    public List<NetworkSettings> Networks { get; set; } = [];
    /// <summary>Die vorgegebenen Netze werden nur einmal eingetragen, damit gelöschte nicht wiederkommen.</summary>
    public bool HasDefaultNetworks { get; set; }
    /// <summary>Früheres Design ohne Farbthemes, wird nur noch für alte Einstellungen gelesen.</summary>
    public ElementTheme Theme { get; set; } = ElementTheme.Default;
    public string? ThemeName { get; set; }
    /// <summary>Kürzel der Sprache, leer für die des Systems.</summary>
    public string Language { get; set; } = "";
    public bool Notifications { get; set; } = true;
    public bool Sound { get; set; } = true;
    public bool Logging { get; set; } = true;
    /// <summary>Früherer Schalter für <see cref="JoinParts"/>, wird nur noch für alte Einstellungen gelesen.</summary>
    public bool ShowJoinPart { get; set; } = true;
    public JoinPartMode JoinParts { get; set; }
    /// <summary>Weitere Wörter, die als Erwähnung zählen, durch Kommas getrennt.</summary>
    public string Keywords { get; set; } = "";
    public bool QuietHours { get; set; }
    public string QuietFrom { get; set; } = "22:00";
    public string QuietTo { get; set; } = "7:00";
    /// <summary>Antworten und Reaktionen im Text erkennen und passend darstellen.</summary>
    public bool ShowReplies { get; set; } = true;
    /// <summary>Zeigt, wer gerade schreibt (IRCv3 typing).</summary>
    public bool ShowTyping { get; set; } = true;
    /// <summary>Teilt anderen mit, dass man schreibt. Von Haus aus aus.</summary>
    public bool SendTyping { get; set; }
    /// <summary>Vorschläge für Nicks, Channels, Befehle und Emojis über dem Eingabefeld.</summary>
    public bool Suggestions { get; set; } = true;
    /// <summary>Ob andere einen verschlüsselten Chat anbieten dürfen.</summary>
    public bool SecureOffers { get; set; } = true;
    /// <summary>Ob auch verschlüsselte Nachrichten lesbar auf der Festplatte landen.</summary>
    public bool LogEncrypted { get; set; }
    /// <summary>Bilder und lange Texte hochladen und als Link senden.</summary>
    public bool ShareUploads { get; set; } = true;
    /// <summary>Kennungen der gewählten Server.</summary>
    public string ImageServer { get; set; } = "";
    public string TextServer { get; set; } = "";
    public List<string> RecentEmojis { get; set; } = [];
    public string DownloadFolder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    /// <summary>Im Router freigegebener Port für direkte Verbindungen, 0 heißt keiner.</summary>
    public int DccPort { get; set; }
    public string DccAddress { get; set; } = "";
    /// <summary>Dichte Spaltenansicht wie in mIRC statt Avataren und Gruppen.</summary>
    public bool CompactChat { get; set; }
    public bool HideSidebar { get; set; }
    /// <summary>Ordner und angeheftete Chats der Chatliste.</summary>
    public ChatFolders Folders { get; set; } = new();
    public bool HideUsers { get; set; }
    public bool AutoUpdate { get; set; } = true;
    /// <summary>Andere Quelle für Updates, zum Beispiel ein eigener Server oder ein Testordner.</summary>
    public string UpdateSource { get; set; } = "";
    public bool ShowPreviews { get; set; } = true;
    public bool PreviewImages { get; set; } = true;
    public bool PreviewVideos { get; set; } = true;
    public bool PreviewLinks { get; set; } = true;
    public bool PreviewTexts { get; set; } = true;
    /// <summary>Vorschauen durch den eigenen Bouncer laden, wenn er das anbietet.</summary>
    public bool PreviewViaBouncer { get; set; } = true;
    /// <summary>Themes, Ordner, Lesezeichen, Kürzel und Whitelist über den eigenen Bouncer abgleichen.</summary>
    public bool SyncViaBouncer { get; set; }
    public PreviewMode Previews { get; set; } = PreviewMode.KnownServices;
    public List<string> DisabledScripts { get; set; } = [];
    /// <summary>Tastenkürzel, die von den Vorgaben abweichen, leer heißt ohne Kürzel.</summary>
    public Dictionary<string, string> Shortcuts { get; set; } = [];
    /// <summary>Eigene Kürzel für Befehle und Skript-Aliase.</summary>
    public List<CommandShortcut> CommandShortcuts { get; set; } = [];

    [JsonIgnore]
    public KeyBindings Keys => new(Shortcuts, CommandShortcuts);

    public bool IsQuietNow => QuietHours && Attention.TryParseTime(QuietFrom, out var from) && Attention.TryParseTime(QuietTo, out var to)
        && Attention.IsQuiet(TimeOnly.FromDateTime(DateTime.Now), from, to);

    public DccOptions ToDccOptions() => new(DownloadFolder, DccPort, DccAddress);

    /// <summary>Es gab noch keine Einstellungen.</summary>
    [JsonIgnore]
    public bool IsFirstStart { get; private set; }
    /// <summary>Ergebnis einer Sicherung, die bei diesem Start eingelesen wurde.</summary>
    [JsonIgnore]
    public string? RestoreMessage { get; private set; }

    /// <summary>Wird vor allem anderen gebraucht, damit schon die ersten Texte in der richtigen Sprache erscheinen.</summary>
    public static string ReadLanguage()
    {
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllText(FilePath));
            return json.RootElement.TryGetProperty(nameof(Language), out var code) ? code.GetString() ?? "" : "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { return ""; }
    }

    public static AppSettings Load()
    {
        AppSettings settings;
        Protect(Folder);
        var restored = Backup.ApplyStaged(Folder);
        var isFirstStart = !File.Exists(FilePath);
        try
        {
            var text = File.ReadAllText(FilePath);
            settings = JsonSerializer.Deserialize<AppSettings>(text) ?? new();
            // Bis zur ersten Serverliste stand genau ein Netz direkt in der Datei.
            if (settings.Networks.Count == 0 && JsonSerializer.Deserialize<NetworkSettings>(text) is { Host.Length: > 0 } single)
                settings.Networks.Add(single);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { settings = new(); }
        catch (JsonException)
        {
            // Beschädigte Datei aufheben, statt sie beim nächsten Speichern zu überschreiben.
            try { File.Move(FilePath, FilePath + ".defekt", overwrite: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            settings = new();
        }

        var nick = settings.Networks.Select(n => n.Nick).FirstOrDefault(n => n.Length > 0) ?? T("gast{0}", Random.Shared.Next(1000, 9999));
        foreach (var (name, host) in new[] { ("Libera.Chat", "irc.libera.chat"), ("hackint", "irc.hackint.org"), ("OFTC", "irc.oftc.net"), ("Rizon", "irc.rizon.net") })
        {
            var known = settings.Networks.FirstOrDefault(n => n.Host == host);
            if (known is { Name: "" }) known.Name = name;
            if (known is null && !settings.HasDefaultNetworks) settings.Networks.Add(new() { Name = name, Host = host, Nick = nick });
        }
        settings.ThemeName ??= settings.Theme switch
        {
            ElementTheme.Light => ThemeManager.Light,
            ElementTheme.Dark => ThemeManager.Dark,
            _ => ThemeManager.System,
        };
        // In der ersten Fassung war „Aus“ ein Eintrag der Auswahl statt eines eigenen Schalters.
        if (settings.Previews == PreviewMode.Off) (settings.ShowPreviews, settings.Previews) = (false, PreviewMode.KnownServices);
        if (!settings.ShowJoinPart) (settings.ShowJoinPart, settings.JoinParts) = (true, JoinPartMode.Hide);
        foreach (var network in settings.Networks) network.AddRules();
        settings.HasDefaultNetworks = true;
        (settings.IsFirstStart, settings.RestoreMessage) = (isFirstStart, restored);
        foreach (var network in settings.Networks.Where(n => n.Name.Length == 0)) network.Name = network.Host;
        return settings;
    }

    /// <summary>Einstellungen und Logs gehen andere Konten auf dem Rechner nichts an. Unter Windows schützt schon der Benutzerordner.</summary>
    private static void Protect(string folder)
    {
        if (OperatingSystem.IsWindows()) return;
        try
        {
            Directory.CreateDirectory(folder);
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            // Erst daneben schreiben, damit ein Absturz die alten Einstellungen nicht zerstört.
            File.WriteAllText(FilePath + ".neu", JsonSerializer.Serialize(this, Json));
            File.Move(FilePath + ".neu", FilePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

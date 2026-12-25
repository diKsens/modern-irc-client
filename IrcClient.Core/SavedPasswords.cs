using System.Text.Json;

namespace IrcClient.Core;

/// <summary>
/// Die gespeicherten Passwörter eines Netzes. Server und TLS gehören dazu, damit geänderte Einstellungen,
/// etwa aus einer fremden Sicherung, sie nicht unbemerkt woandershin oder unverschlüsselt schicken.
/// </summary>
/// <param name="AllowsPlain">Der Nutzer hat zugestimmt, sie ohne TLS zu senden.</param>
public sealed record SavedPasswords(string Host, bool AllowsPlain, string Account, string Server)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsEmpty => Account.Length + Server.Length == 0;

    /// <returns>Warum sie für diese Verbindung nicht gelten, sonst null.</returns>
    public string? Refuse(string host, bool useTls) =>
        !Host.Equals(host, StringComparison.OrdinalIgnoreCase) ? T("Das gespeicherte Passwort gilt für {0}. Gib es neu ein.", Host) :
        !useTls && !AllowsPlain ? T("Das gespeicherte Passwort geht nicht ohne deine Zustimmung unverschlüsselt durchs Netz. Schalte TLS ein oder verbinde einmal von Hand.") : null;

    /// <exception cref="IOException">Der Passwortspeicher fehlt oder lehnt ab.</exception>
    public void Save(string id) => PasswordVault.Save(id, $"Modern IRC Client: {Host}", JsonSerializer.Serialize(this));

    /// <exception cref="IOException">Der Passwortspeicher fehlt oder lehnt ab, oder dort steht nichts Brauchbares.</exception>
    public static SavedPasswords Load(string id)
    {
        try
        {
            if (PasswordVault.Load(id) is { } text && JsonSerializer.Deserialize<SavedPasswords>(text) is { Host: not null, Account: not null, Server: not null } saved) return saved;
        }
        catch (JsonException) { }
        throw new IOException(T("Das gespeicherte Passwort fehlt auf diesem Rechner. Gib es neu ein."));
    }
}

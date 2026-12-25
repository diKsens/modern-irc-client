using System.Text.Json;
using Noise;

namespace IrcClient.Core;

public enum KeyTrust
{
    /// <summary>Der Schlüssel ist noch nicht verglichen worden.</summary>
    Unverified,
    Verified,
    /// <summary>Zu diesem Nick gehörte bisher ein anderer Schlüssel.</summary>
    Changed,
}

/// <summary>Der eigene Dauerschlüssel und die Schlüssel der Leute, mit denen schon verschlüsselt geschrieben wurde.</summary>
public sealed class SecureIdentity
{
    private sealed record Contact(byte[] Key, bool IsVerified);

    private sealed record Data(byte[] PrivateKey, byte[] PublicKey, Dictionary<string, Contact> Contacts);

    private readonly string? _path;
    private readonly Data _data;

    private SecureIdentity(string? path, Data data) => (_path, _data) = (path, data);

    internal byte[] PrivateKey => _data.PrivateKey;
    internal byte[] PublicKey => _data.PublicKey;

    /// <summary>Lädt den Schlüssel oder legt beim ersten Mal einen an.</summary>
    /// <param name="path">null für einen Schlüssel nur für diese Sitzung.</param>
    /// <exception cref="IOException">Die Datei ist da, aber nicht lesbar. Ein neuer Schlüssel würde alle Vergleiche entwerten.</exception>
    public static SecureIdentity Load(string? path)
    {
        if (path is not null && File.Exists(path))
        {
            try
            {
                if (JsonSerializer.Deserialize<Data>(File.ReadAllText(path)) is { PrivateKey.Length: 32, PublicKey.Length: 32, Contacts: not null } data) return new(path, data);
            }
            catch (JsonException) { }
            catch (UnauthorizedAccessException ex) { throw new IOException(ex.Message, ex); }
            throw new IOException(T("Die Schlüsseldatei {0} ist beschädigt.", path));
        }
        using var pair = KeyPair.Generate();
        var created = new SecureIdentity(path, new([.. pair.PrivateKey], [.. pair.PublicKey], []));
        created.Save();
        return created;
    }

    internal KeyTrust Check(string contact, byte[] key) => !_data.Contacts.TryGetValue(contact, out var known) ? KeyTrust.Unverified
        : !known.Key.AsSpan().SequenceEqual(key) ? KeyTrust.Changed
        : known.IsVerified ? KeyTrust.Verified : KeyTrust.Unverified;

    /// <exception cref="IOException">Die Datei lässt sich nicht schreiben.</exception>
    internal void Trust(string contact, byte[] key, bool isVerified)
    {
        _data.Contacts[contact] = new(key, isVerified);
        Save();
    }

    private void Save()
    {
        if (_path is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
            // Unter Windows schützt schon der Benutzerordner vor anderen Konten.
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            File.Delete(_path + ".neu");
            using (var file = new FileStream(_path + ".neu", options)) JsonSerializer.Serialize(file, _data);
            File.Move(_path + ".neu", _path, overwrite: true);
        }
        catch (UnauthorizedAccessException ex) { throw new IOException(ex.Message, ex); }
    }
}

using System.Text.Json;

namespace IrcClient.Core;

/// <summary>
/// IRCv3 Strict Transport Security: Server, die verlangt haben, nur noch verschlüsselt erreicht zu werden.
/// Ohne Dateipfad gelten die Vorgaben nur, solange das Programm läuft.
/// </summary>
public sealed class StsPolicies(string? path = null)
{
    public sealed record Policy(int Port, DateTimeOffset Expires);

    private Dictionary<string, Policy>? _policies;

    private Dictionary<string, Policy> Policies => _policies ??= Load();

    public Policy? Find(string host) =>
        Policies.TryGetValue(host.ToLowerInvariant(), out var policy) && policy.Expires > DateTimeOffset.UtcNow ? policy : null;

    /// <param name="seconds">So lange gilt die Vorgabe ab jetzt, 0 hebt sie auf.</param>
    public void Remember(string host, int port, long seconds)
    {
        var key = host.ToLowerInvariant();
        if (seconds <= 0)
        {
            if (!Policies.Remove(key)) return;
        }
        else Policies[key] = new(port, DateTimeOffset.UtcNow.AddSeconds(Math.Min(seconds, 10L * 365 * 24 * 3600)));
        Save();
    }

    private Dictionary<string, Policy> Load()
    {
        try
        {
            if (path is not null && File.Exists(path))
                return JsonSerializer.Deserialize<Dictionary<string, Policy>>(File.ReadAllText(path)) ?? [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return [];
    }

    private void Save()
    {
        if (path is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            File.WriteAllText(path, JsonSerializer.Serialize(_policies));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

using System.Net.Security;

namespace IrcClient.Core;

public sealed record PairedNetwork(string Name, string Nick);

/// <summary>Das Ergebnis des Koppelns: der Nutzer beim Bouncer und seine Netze.</summary>
public sealed record Pairing(string User, IReadOnlyList<PairedNetwork> Networks);

/// <summary>
/// Koppelt dieses Gerät mit einem Bouncer: Mit einem Einmal-Code merkt sich der Bouncer das Client-Zertifikat,
/// danach meldet sich der Client ohne Passwort an.
/// </summary>
public static class BouncerPairing
{
    private const int MaxNetworks = 100;

    /// <exception cref="IOException">Code falsch oder der Bouncer antwortet nicht wie erwartet.</exception>
    public static Task<Pairing> PairAsync(string host, int port, string code, string certificatePath, string device, CancellationToken ct) =>
        PairAsync(host, port, code, certificatePath, device, null, ct);

    internal static async Task<Pairing> PairAsync(string host, int port, string code, string certificatePath, string device,
        RemoteCertificateValidationCallback? serverValidation, CancellationToken ct)
    {
        code = code.Trim();
        if (code.Length == 0 || code.Any(char.IsWhiteSpace)) throw new IOException(T("Der Code ist falsch oder abgelaufen."));

        using var certificate = ClientCertificate.Load(certificatePath);
        await using var connection = new IrcConnection { ServerValidation = serverValidation };
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            // Nur mit TLS, sonst ginge der Code offen durchs Netz und es gäbe kein Zertifikat.
            await connection.ConnectAsync(host, port, true, limit.Token, certificate);
            var name = string.Concat(device.Where(c => !char.IsControl(c)).Take(30));
            await connection.SendAsync($"PAIR {code} :{name}", urgent: true, limit.Token);

            var networks = new List<PairedNetwork>();
            await foreach (var line in connection.ReadLinesAsync(limit.Token))
            {
                if (IrcMessage.Parse(line) is not { } m) continue;
                if (m.Command == "464") throw new IOException(T("Der Code ist falsch oder abgelaufen."));
                if (m.Command != "PAIRED") break;
                if (m.Parameters.Count == 1) return new(m[0], networks);
                // Die Namen landen in den Einstellungen und in Anmeldezeilen.
                if (networks.Count < MaxNetworks && m[1].Length > 0 && NetworkNick(m[2])) networks.Add(new(m[1], m[2]));
            }
            throw new IOException(T("Der Server kennt das Koppeln nicht."));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new IOException(T("Der Server antwortet nicht.")); }
        catch (Exception ex) when (ex is System.Net.Sockets.SocketException or System.Security.Authentication.AuthenticationException or InvalidDataException)
        {
            throw new IOException(ex.Message, ex);
        }
    }

    private static bool NetworkNick(string nick) => nick.Length > 0 && !nick.Any(char.IsWhiteSpace);
}

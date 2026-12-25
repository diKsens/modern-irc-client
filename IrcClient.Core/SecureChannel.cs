using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Noise;

namespace IrcClient.Core;

/// <summary>
/// Ende-zu-Ende-Verschlüsselung zwischen zwei Personen: Noise_XX_25519_ChaChaPoly_SHA256 aus der Bibliothek Noise.NET.
/// Jeder Chat bekommt neue Schlüssel, alte Nachrichten bleiben also auch geschützt, wenn der Dauerschlüssel später bekannt wird.
/// </summary>
internal sealed class SecureChannel : IDisposable
{
    /// <summary>Prüfsumme, die jede Nachricht länger macht.</summary>
    public const int Overhead = 16;

    private static readonly Protocol Protocol = new(HandshakePattern.XX, CipherFunction.ChaChaPoly, HashFunction.Sha256);

    private readonly HandshakeState _handshake;
    private Transport? _transport;

    /// <param name="binding">Muss auf beiden Seiten gleich sein, sonst scheitert der Aufbau.</param>
    public SecureChannel(bool isInitiator, byte[] privateKey, string binding) =>
        _handshake = Protocol.Create(isInitiator, Encoding.UTF8.GetBytes("ModernIrcClient E2E 2\n" + binding), privateKey);

    public bool IsReady => _transport is not null;

    /// <summary>Der Dauerschlüssel der Gegenseite, sobald <see cref="IsReady"/> gilt.</summary>
    public byte[] RemoteKey { get; private set; } = [];

    /// <summary>Die nächste eigene Nachricht des Verbindungsaufbaus.</summary>
    public byte[] WriteHandshake()
    {
        var buffer = new byte[Protocol.MaxMessageLength];
        var (length, _, transport) = _handshake.WriteMessage(default, buffer);
        Complete(transport);
        return buffer[..length];
    }

    /// <exception cref="CryptographicException">Die Nachricht passt nicht oder wurde verändert.</exception>
    public void ReadHandshake(byte[] message) => Guard(() =>
    {
        var (_, _, transport) = _handshake.ReadMessage(message, new byte[Protocol.MaxMessageLength]);
        Complete(transport);
        return 0;
    });

    public byte[] Encrypt(byte[] plain)
    {
        var buffer = new byte[plain.Length + Overhead];
        return buffer[.._transport!.WriteMessage(plain, buffer)];
    }

    /// <exception cref="CryptographicException">Die Nachricht wurde verändert, wiederholt, oder davor fehlt eine.</exception>
    public byte[] Decrypt(byte[] message) => Guard(() =>
    {
        var buffer = new byte[message.Length];
        return buffer[.._transport!.ReadMessage(message, buffer)];
    });

    public void Dispose()
    {
        _transport?.Dispose();
        _handshake.Dispose();
    }

    private void Complete(Transport? transport)
    {
        if (transport is null) return;
        RemoteKey = _handshake.RemoteStaticPublicKey.ToArray();
        _transport = transport;
    }

    /// <summary>Zu kurze oder verspätete Nachrichten meldet die Bibliothek mit anderen Ausnahmen.</summary>
    private static T Guard<T>(Func<T> read)
    {
        try { return read(); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { throw new CryptographicException(ex.Message, ex); }
    }

    /// <summary>60 Ziffern, die beide Seiten gleich sehen, solange niemand dazwischensitzt.</summary>
    public static string SafetyNumber(byte[] a, byte[] b)
    {
        var (first, second) = a.AsSpan().SequenceCompareTo(b) < 0 ? (a, b) : (b, a);
        var hash = SHA512.HashData([.. "ModernIrcClient Sicherheitsnummer 1"u8, .. first, .. second]);
        var padded = new byte[8];
        return string.Join(' ', Enumerable.Range(0, 12).Select(i =>
        {
            hash.AsSpan(i * 5, 5).CopyTo(padded.AsSpan(3));
            return (BinaryPrimitives.ReadUInt64BigEndian(padded) % 100_000).ToString("D5");
        }));
    }
}

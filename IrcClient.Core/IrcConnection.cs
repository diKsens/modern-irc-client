using System.Diagnostics;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Runtime.CompilerServices;
using System.Text;

namespace IrcClient.Core;

/// <summary>Zeilenbasierte Verbindung zu einem IRC-Server, wahlweise mit TLS.</summary>
public sealed class IrcConnection : IAsyncDisposable
{
    public const int MaxLineBytes = 510; // 512 abzüglich CR LF
    private const int MaxIncomingLine = 16 * 1024;
    private const int MaxTagBytes = 8191; // IRCv3 message-tags, Server- und Client-Tags zusammen, wie ein Bouncer sie weiterreicht.

    // Flutschutz nach RFC 1459, Abschnitt 8.10: jede Zeile kostet 2 Sekunden, 10 Sekunden Vorsprung sind erlaubt.
    private static readonly TimeSpan LineCost = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan Burst = TimeSpan.FromSeconds(10);

    private static readonly UTF8Encoding StrictUtf8 = new(false, throwOnInvalidBytes: true);

    private readonly TcpClient _tcp = new();
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly SemaphoreSlim _floodLock = new(1, 1);
    private Stream? _stream;
    private long _floodClock;

    public string TransportInfo { get; private set; } = "";

    /// <summary>Nur für Tests mit selbst erzeugtem Server-Zertifikat.</summary>
    internal RemoteCertificateValidationCallback? ServerValidation { get; set; }

    public System.Net.IPAddress? LocalAddress => (_tcp.Client?.LocalEndPoint as System.Net.IPEndPoint)?.Address is { } address
        ? address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address
        : null;

    /// <summary>Wird gerufen, sobald die TCP-Verbindung steht, noch vor TLS, mit eigener und fremder Adresse.</summary>
    public Action<System.Net.IPEndPoint, System.Net.IPEndPoint>? SocketConnected { get; set; }

    /// <summary>Schränkt ein, zu welchen Adressen verbunden werden darf, null für alle.</summary>
    public Func<System.Net.IPAddress, bool>? AllowAddress { get; set; }

    private Stream Stream => _stream ?? throw new InvalidOperationException(T("Nicht verbunden."));

    public async Task ConnectAsync(string host, int port, bool useTls, CancellationToken ct, X509Certificate2? certificate = null)
    {
        if (AllowAddress is { } allowed)
        {
            // Erst nach der Namensauflösung prüfen, sonst käme man über einen fremden Namen doch dorthin.
            var addresses = (await System.Net.Dns.GetHostAddressesAsync(host, ct)).Where(allowed).ToArray();
            if (addresses.Length == 0) throw new IOException(T("Die Adresse {0} ist nicht erlaubt.", host));
            await _tcp.ConnectAsync(addresses, port, ct);
        }
        else await _tcp.ConnectAsync(host, port, ct);
        _tcp.NoDelay = true;
        if (SocketConnected is { } connected && _tcp.Client is { LocalEndPoint: System.Net.IPEndPoint local, RemoteEndPoint: System.Net.IPEndPoint remote }) connected(local, remote);
        _stream = _tcp.GetStream();
        TransportInfo = T("unverschlüsselt");

        if (useTls)
        {
            // Zertifikat und Hostname prüft .NET gegen den Zertifikatsspeicher des Systems.
            var tls = new SslStream(_stream);
            _stream = tls;
            var options = new SslClientAuthenticationOptions { TargetHost = host, RemoteCertificateValidationCallback = ServerValidation };
            // Als Kontext, damit das Zertifikat auch ohne passende Ausstellerliste des Servers mitgeht.
            if (certificate is not null) options.ClientCertificateContext = SslStreamCertificateContext.Create(certificate, null, offline: true);
            await tls.AuthenticateAsClientAsync(options, ct);
            TransportInfo = $"{tls.SslProtocol}, {tls.NegotiatedCipherSuite}";
        }
    }

    /// <summary>Liest Zeilen, bis der Server die Verbindung schließt.</summary>
    public async IAsyncEnumerable<string> ReadLinesAsync([EnumeratorCancellation] CancellationToken ct)
    {
        var buffer = new byte[MaxIncomingLine];
        var filled = 0;

        while (true)
        {
            var read = await Stream.ReadAsync(buffer.AsMemory(filled), ct);
            if (read == 0) yield break;
            filled += read;

            var start = 0;
            int length;
            while ((length = Array.IndexOf(buffer, (byte)'\n', start, filled - start) - start) >= 0)
            {
                var line = Decode(buffer.AsSpan(start, length).TrimEnd((byte)'\r'));
                start += length + 1;
                if (line.Length > 0) yield return line;
            }

            filled -= start;
            Buffer.BlockCopy(buffer, start, buffer, 0, filled);
            if (filled == buffer.Length) throw new InvalidDataException(T("Der Server hat eine zu lange Zeile gesendet."));
        }
    }

    /// <summary>Viele Netze enthalten noch Nachrichten in Latin-1, deshalb der Rückfall bei ungültigem UTF-8.</summary>
    internal static string Decode(ReadOnlySpan<byte> bytes)
    {
        try { return StrictUtf8.GetString(bytes); }
        catch (DecoderFallbackException) { return Encoding.Latin1.GetString(bytes); }
    }

    public async Task SendAsync(string line, bool urgent = false, CancellationToken ct = default)
    {
        Validate(line);
        if (!urgent) await WaitForFloodLimitAsync(ct);

        var bytes = Encoding.UTF8.GetBytes(line + "\r\n");
        await _writeLock.WaitAsync(ct);
        try
        {
            await Stream.WriteAsync(bytes, ct);
            await Stream.FlushAsync(ct);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    internal static void Validate(string line)
    {
        // Zeilenumbrüche würden sonst weitere IRC-Befehle einschleusen.
        if (line.AsSpan().IndexOfAny('\r', '\n', '\0') >= 0)
            throw new ArgumentException(T("Eine IRC-Zeile darf keine Zeilenumbrüche enthalten."));
        // Tags zählen nicht zu den 512 Bytes.
        var rest = line.AsSpan();
        if (rest.StartsWith("@"))
        {
            var end = rest.IndexOf(' ') + 1;
            if (end == 0 || Encoding.UTF8.GetByteCount(rest[..end]) > MaxTagBytes) throw new ArgumentException(T("Die Zeile ist zu lang (maximal 512 Bytes)."));
            rest = rest[end..];
        }
        if (Encoding.UTF8.GetByteCount(rest) > MaxLineBytes)
            throw new ArgumentException(T("Die Zeile ist zu lang (maximal 512 Bytes)."));
    }

    private async Task WaitForFloodLimitAsync(CancellationToken ct)
    {
        await _floodLock.WaitAsync(ct);
        try
        {
            var now = Stopwatch.GetTimestamp();
            _floodClock = Math.Max(_floodClock, now) + (long)(LineCost.TotalSeconds * Stopwatch.Frequency);
            var ahead = Stopwatch.GetElapsedTime(now, _floodClock) - Burst;
            if (ahead > TimeSpan.Zero) await Task.Delay(ahead, ct);
        }
        finally
        {
            _floodLock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_stream is not null)
        {
            try { await _stream.DisposeAsync(); }
            catch (IOException) { } // Die Gegenseite war schneller.
        }
        _tcp.Dispose();
    }
}

using System.Globalization;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;

namespace IrcClient.Core;

/// <summary>
/// DCC über das Relais des eigenen Bouncers, für Geräte hinter CGNAT: Der Client verbindet sich mit einem
/// Einmal-Schlüssel per TLS zum Bouncer, der die Daten zur Gegenseite durchleitet.
/// </summary>
public sealed partial class IrcSession
{
    private bool _hasRelay, _hasTunnel, _toldAboutLogin;

    /// <summary>
    /// Ob die Anmeldung die eines Bouncers ist ("nutzer/netz"). Dass ein Server sich als Bouncer vorstellt, reicht nicht:
    /// Sonst bekäme jeder Server Einstellungen und Vorschauen und könnte Tastenkürzel unterschieben.
    /// </summary>
    private bool IsBouncerLogin => _options.Account.Contains('/') || _options.ServerPassword?.Split(':')[0].Contains('/') == true;
    private SynchronizationContext? _relayContext;

    /// <summary>Ob dieser Bouncer Vorschauen durchleiten kann. Bleibt nach einer Trennung wahr, damit dann nicht plötzlich direkt geladen wird.</summary>
    public bool OffersTunnel { get; private set; }

    /// <summary>Der Bouncer kann Einstellungen abgleichen.</summary>
    public bool OffersSync { get; private set; }
    public event Action? SyncOffered;
    private long _relayRequest;
    /// <summary>Worauf eine Antwort des Bouncers erwartet wird: "A" angenommenes Angebot, "S" eigenes Angebot.</summary>
    private readonly Dictionary<(string Kind, long Number), TaskCompletionSource<string>> _relayWaits = [];

    /// <summary>Nur für Tests: ersetzt die Verbindung zum Bouncer.</summary>
    internal Func<CancellationToken, Task<Stream>>? RelayStream { get; init; }

    private void ResetRelay()
    {
        _hasRelay = _hasTunnel = OffersSync = _toldAboutLogin = false;
        foreach (var wait in _relayWaits.Values) wait.TrySetException(new IOException(T("Die Verbindung zum Bouncer ist getrennt.")));
        _relayWaits.Clear();
    }

    private void OnRelay(string line)
    {
        var words = line.Split(' ', 6);
        if (!IsBouncerLogin)
        {
            if (!_toldAboutLogin) Info(Status, T("Abgleich, Vorschau und DCC über den Bouncer gibt es nur, wenn du dich als „nutzer/netz“ anmeldest."));
            _toldAboutLogin = true;
            return;
        }
        if (words is ["RELAY", "ON"]) _hasRelay = true;
        else if (words is ["SYNC", "ON"])
        {
            OffersSync = true;
            SyncOffered?.Invoke();
        }
        else if (words is ["TUNNEL", "ON"])
        {
            (_hasTunnel, OffersTunnel) = (true, true);
            _relayContext = SynchronizationContext.Current;
        }
        else if (words is ["RELAY", "OFFER", _, _, "SEND" or "CHAT", _]) OnRelayOffer(words);
        else if (words is ["RELAY", "GO", var kind, var number, var token] && Number(number, out var go) && _relayWaits.Remove((kind, go), out var wait))
            wait.TrySetResult(token);
        else if (words.Length >= 5 && words[1] == "FAIL" && Number(words[3], out var failed) && _relayWaits.Remove((words[2], failed), out var refused))
            refused.TrySetException(new IOException(string.Join(' ', words.Skip(4))));
    }

    private static bool Number(string text, out long value) => long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);

    /// <summary>"RELAY OFFER Nummer nick!nutzer@host SEND|CHAT Größe Name"; der Name darf Leerzeichen enthalten.</summary>
    private void OnRelayOffer(string[] words)
    {
        if (!Number(words[2], out var id)) return;
        var parts = words[5].Split(' ', 2);
        if (parts.Length < 2 || !Number(parts[0], out var size)) return;
        var isChat = words[4] == "CHAT";
        if (Transfers.Count(t => t.State == DccState.Offered) >= MaxOpenOffers) return;
        var from = words[3].Split('!', 2);
        // Das Angebot selbst sieht der Client nicht, deshalb nennt der Bouncer die Adresse der Gegenseite mit.
        if (from.Length == 2 && from[1].Split('@') is [_, { Length: > 0 } host]) _hosts[Features.Fold(from[0])] = host;
        var transfer = new DccTransfer(this, from[0], true, isChat, isChat ? "" : DccOffer.SafeFileName(parts[1]), size) { RelayOffer = id };
        Transfers.Add(transfer);
        DccOffered?.Invoke(transfer);
    }

    private Task<string> WaitForRelay(string kind, long number, CancellationToken ct)
    {
        var wait = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        _relayWaits[(kind, number)] = wait;
        return wait.Task.WaitAsync(ct);
    }

    private async Task AcceptOverRelayAsync(DccTransfer transfer, long id)
    {
        transfer.State = DccState.Waiting;
        transfer.Status = T("Verbinde …");
        await RunDccAsync(transfer, async ct =>
        {
            var existing = transfer.IsChat ? 0 : PreparePartial(transfer);
            var go = WaitForRelay("A", id, ct);
            await SendAsync($"PRIVMSG {ReadModule} :RELAY ACCEPT {id} {existing}");
            var (stream, start) = await OpenRelayAsync(transfer, await go, ct);
            if (start > existing)
            {
                stream.Dispose();
                throw new IOException(T("Der Absender will an einer falschen Stelle fortsetzen."));
            }
            // Ging der Bouncer von vorn los, ist wie bei direktem DCC bei einem Abbruch unklar, was angekommen ist.
            transfer.ResumeTimedOut = existing > 0 && start == 0;
            transfer.StartAt = start;
            return stream;
        }, (stream, progress) => transfer.IsChat ? RunChatAsync(transfer, stream) : DownloadAsync(transfer, stream, progress));
    }

    private void OfferOverRelay(DccTransfer transfer, Func<Stream, IProgress<long>, Task> run)
    {
        var request = ++_relayRequest;
        Transfers.Add(transfer);
        transfer.State = DccState.Waiting;
        transfer.Status = T("Warte auf {0}", transfer.Nick);
        _ = RunDccAsync(transfer, async ct =>
        {
            var go = WaitForRelay("S", request, ct);
            await SendAsync($"PRIVMSG {ReadModule} :" + (transfer.IsChat
                ? $"RELAY CHAT {request} {transfer.Nick}"
                : $"RELAY SEND {request} {transfer.Nick} {transfer.Size} {DccOffer.SafeFileName(transfer.FileName)}"));
            var (stream, start) = await OpenRelayAsync(transfer, await go, ct);
            transfer.StartAt = start < transfer.Size ? start : 0;
            return stream;
        }, run);
    }

    /// <summary>Eine Leitung zu einer Webseite durch den Bouncer. Darf von jedem Thread aufgerufen werden.</summary>
    /// <exception cref="IOException">Der Bouncer ist nicht da oder lehnt ab.</exception>
    public Task<Stream> OpenTunnelAsync(string host, int port, CancellationToken ct)
    {
        var result = new TaskCompletionSource<Stream>(TaskCreationOptions.RunContinuationsAsynchronously);
        async void Start(object? _)
        {
            try
            {
                if (!_hasTunnel || host.Length is 0 or > 255 || host.Any(c => c <= ' ')) throw new IOException(T("Die Verbindung zum Bouncer ist getrennt."));
                var request = ++_relayRequest;
                var go = WaitForRelay("T", request, ct);
                // Ohne Flutschutz, eine Seite braucht oft mehrere Leitungen und die Zeile geht nur an den Bouncer.
                await SendAsync($"PRIVMSG {ReadModule} :RELAY TUNNEL {request} {host} {port}", urgent: true);
                var (stream, _) = await OpenRelayAsync(null, await go, ct);
                if (!result.TrySetResult(stream)) stream.Dispose();
            }
            catch (Exception ex) { result.TrySetException(ex); }
        }
        if (_relayContext is { } context) context.Post(Start, null);
        else Start(null);
        return result.Task;
    }

    private const int MaxSyncAnswer = 16 << 20;

    /// <summary>Schickt eine Anfrage zum Abgleich an den Bouncer und liefert die Antwort.</summary>
    /// <exception cref="IOException">Der Bouncer ist nicht da oder antwortet nicht.</exception>
    public async Task<byte[]> ExchangeSyncAsync(byte[] request, CancellationToken ct = default)
    {
        if (!OffersSync) throw new IOException(T("Die Verbindung zum Bouncer ist getrennt."));
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromMinutes(1));
        try
        {
            var number = ++_relayRequest;
            var go = WaitForRelay("Y", number, limit.Token);
            await SendAsync($"PRIVMSG {ReadModule} :RELAY SYNC {number} 0", urgent: true);
            var (stream, _) = await OpenRelayAsync(null, await go, limit.Token);
            using (stream)
            {
                var length = new byte[4];
                System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(length, request.Length);
                await stream.WriteAsync(length, limit.Token);
                await stream.WriteAsync(request, limit.Token);
                await stream.FlushAsync(limit.Token);
                await stream.ReadExactlyAsync(length, limit.Token);
                var size = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(length);
                if (size is < 0 or > MaxSyncAnswer) throw new IOException(T("Der Abgleich ist fehlgeschlagen."));
                var answer = new byte[size];
                await stream.ReadExactlyAsync(answer, limit.Token);
                return answer;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new IOException(T("Der Server antwortet nicht.")); }
    }

    /// <summary>Verbindet zum Bouncer und wartet, bis die Gegenseite da ist.</summary>
    /// <returns>Die Leitung und die Stelle, ab der übertragen wird.</returns>
    private async Task<(Stream Stream, long Start)> OpenRelayAsync(DccTransfer? transfer, string token, CancellationToken ct)
    {
        var stream = await (RelayStream ?? ConnectToRelayAsync)(ct);
        try
        {
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"RELAY {token}\r\n"), ct);
            await stream.FlushAsync(ct);

            // Byteweise, denn gleich hinter der Zeile können schon Daten der Gegenseite folgen.
            var line = new List<byte>();
            var one = new byte[1];
            while (true)
            {
                if (await stream.ReadAsync(one, ct) == 0 || line.Count > 500) throw new IOException(T("Die Verbindung zum Bouncer ist getrennt."));
                if (one[0] == '\n') break;
                line.Add(one[0]);
            }
            var words = Encoding.UTF8.GetString([.. line]).TrimEnd('\r').Split(' ');
            if (words.Length < 2 || words[0] != "OK" || !Number(words[1], out var start))
                throw new IOException(words[0] == "FAIL" ? string.Join(' ', words.Skip(1)) : T("Die Verbindung zum Bouncer ist getrennt."));

            // Nennt der Bouncer eine Adresse, kam die Gegenseite auf seinen offenen Port. Das kann jeder sein,
            // deshalb gilt dieselbe Prüfung wie bei einem eigenen Port, bevor ein Byte fließt.
            if (transfer is not null && words.Length > 2 && IPAddress.TryParse(words[2], out var address)
                && !await IsHostOfAsync(transfer.Nick, address, ct) && !(ConfirmDccPeer is { } confirm && await confirm(transfer, address, ct)))
                throw new IOException(T("Die Verbindung von {0} gehört nicht erkennbar zu {1}.", address, transfer.Nick));
            return (stream, start);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    private async Task<Stream> ConnectToRelayAsync(CancellationToken ct)
    {
        var tcp = new TcpClient();
        try
        {
            await tcp.ConnectAsync(_options.Host, _options.Port, ct);
            var tls = new SslStream(tcp.GetStream()); // Schließt mit der Leitung auch die Verbindung.
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = _options.Host }, ct);
            return tls;
        }
        catch (Exception ex)
        {
            tcp.Dispose();
            if (ex is System.Security.Authentication.AuthenticationException) throw new IOException(ex.Message, ex);
            throw;
        }
    }
}

using System.Collections.ObjectModel;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace IrcClient.Core;

public sealed partial class IrcSession
{
    private const int MaxOpenOffers = 10;
    private static readonly TimeSpan DccWait = TimeSpan.FromMinutes(3);

    /// <summary>So lange darf der Absender überlegen, ob er eine Übertragung fortsetzt.</summary>
    internal TimeSpan ResumeWait { get; init; } = TimeSpan.FromSeconds(20);

    public ObservableCollection<DccTransfer> Transfers { get; } = [];

    public DccOptions Dcc { get; set; } = new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"));

    /// <summary>Jemand bietet eine Datei oder einen Chat an.</summary>
    public event Action<DccTransfer>? DccOffered;

    /// <summary>
    /// Fragt den Nutzer, ob eine Verbindung von dieser Adresse wirklich zur Übertragung gehört, wenn der Client es nicht selbst erkennt.
    /// Ohne Antwortmöglichkeit wird sie abgewiesen.
    /// </summary>
    public Func<DccTransfer, IPAddress, CancellationToken, Task<bool>>? ConfirmDccPeer { get; set; }

    /// <summary>Der zuletzt gesehene Host zu einem Nick.</summary>
    private readonly Dictionary<string, string> _hosts = [];

    /// <summary>Nur für Tests auf einem einzigen Rechner.</summary>
    internal bool AllowLoopbackDcc { get; init; }

    // ---- Anbieten ----

    public async Task SendFileAsync(string nick, string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists) throw new ArgumentException(T("Die Datei {0} gibt es nicht.", path));
        if (file.Length == 0) throw new ArgumentException(T("Die Datei ist leer."));
        var transfer = new DccTransfer(this, nick, false, false, file.Name, file.Length) { Path = path, Token = NewToken(), Port = Dcc.Port };
        await OfferAsync(transfer, $"SEND \"{DccOffer.SafeFileName(file.Name)}\"", $" {file.Length}", async (stream, progress) =>
        {
            await using var source = File.OpenRead(path);
            source.Position = transfer.StartAt;
            await DccFile.SendAsync(stream, source, progress, transfer.Cancellation);
        });
    }

    public Task OfferChatAsync(string nick)
    {
        var transfer = new DccTransfer(this, nick, false, true, "", 0) { Token = NewToken() };
        return OfferAsync(transfer, "CHAT chat", "", (stream, _) => RunChatAsync(transfer, stream));
    }

    private async Task OfferAsync(DccTransfer transfer, string kind, string size, Func<Stream, IProgress<long>, Task> run)
    {
        if (_hasRelay)
        {
            OfferOverRelay(transfer, run);
            return;
        }
        TcpListener? listener = null;
        try
        {
            if (Dcc.Port > 0)
            {
                listener = Listen(Dcc.Port);
                var address = await OwnAddressAsync();
                await SendCtcpAsync(transfer.Nick, $"DCC {kind} {DccOffer.FormatAddress(address)} {Dcc.Port}{size}");
            }
            // Ohne freigegebenen Port soll die Gegenseite lauschen. Die Adresse ist dabei nur ein Platzhalter.
            else await SendCtcpAsync(transfer.Nick, $"DCC {kind} {DccOffer.FormatAddress(IPAddress.Parse("199.0.0.1"))} 0{size} {transfer.Token}");
        }
        catch (Exception ex)
        {
            listener?.Dispose();
            if (ex is SocketException) throw new InvalidOperationException(T("Port {0} ist nicht frei: {1}", Dcc.Port, ex.Message));
            throw;
        }

        Transfers.Add(transfer);
        transfer.State = DccState.Waiting;
        transfer.Status = T("Warte auf {0}", transfer.Nick);
        _ = RunDccAsync(transfer, async ct =>
        {
            if (listener is not null) return (await AcceptPeerAsync(transfer, listener, ct)).GetStream();
            var answer = await transfer.Answer.Task.WaitAsync(ct);
            return (await ConnectAsync(answer.Address, answer.Port, ct)).GetStream();
        }, run);
    }

    // ---- Annehmen ----

    private void OnDcc(string nick, string argument)
    {
        if (DccResume.Parse(argument) is { } resume)
        {
            OnDccResume(nick, resume);
            return;
        }
        if (DccOffer.Parse(argument) is not { } offer)
        {
            Info(Status, T("Unbekannte DCC-Anfrage von {0}", nick));
            return;
        }

        // Antwort auf ein eigenes passives Angebot: gleiches Token, jetzt mit Port. Nur vom angefragten Nick annehmen.
        if (!offer.IsPassive && offer.Token.Length > 0)
        {
            Transfers.FirstOrDefault(t => t is { IsIncoming: false, State: DccState.Waiting } && t.Token == offer.Token && Features.Same(t.Nick, nick))
                ?.Answer.TrySetResult(offer);
            return;
        }

        if (Transfers.Count(t => t.State == DccState.Offered) >= MaxOpenOffers) return;
        var transfer = new DccTransfer(this, nick, true, offer.IsChat, offer.FileName, offer.Size) { Offer = offer };
        Transfers.Add(transfer);
        DccOffered?.Invoke(transfer);
    }

    private void OnDccResume(string nick, DccResume resume)
    {
        if (resume.IsAccept)
        {
            Transfers.FirstOrDefault(t => t is { IsIncoming: true, State: DccState.Waiting or DccState.Running, Offer: { } offer } && resume.Matches(offer.Port, offer.Token) && Features.Same(t.Nick, nick))
                ?.ResumeAnswer.TrySetResult(resume.Position);
            return;
        }

        var transfer = Transfers.FirstOrDefault(t => t is { IsIncoming: false, IsChat: false, State: DccState.Waiting } && resume.Matches(t.Port, t.Token) && Features.Same(t.Nick, nick));
        if (transfer is null || resume.Position <= 0 || resume.Position >= transfer.Size) return;
        transfer.StartAt = resume.Position;
        Post($"PRIVMSG {nick} :\u0001DCC ACCEPT \"{DccOffer.SafeFileName(transfer.FileName)}\" {resume.Port} {resume.Position} {resume.Token}".TrimEnd() + "\u0001");
    }

    internal async Task AcceptDccAsync(DccTransfer transfer)
    {
        if (transfer is { State: DccState.Offered, RelayOffer: { } id })
        {
            await AcceptOverRelayAsync(transfer, id);
            return;
        }
        if (transfer is not { State: DccState.Offered, Offer: { } offer }) return;
        transfer.State = DccState.Waiting;
        transfer.Status = T("Verbinde …");

        await RunDccAsync(transfer, async ct =>
        {
            if (!offer.IsChat) transfer.StartAt = await PrepareDownloadAsync(transfer, offer, ct);
            if (!offer.IsPassive) return (await ConnectAsync(offer.Address, offer.Port, ct)).GetStream();

            using var listener = Listen(Dcc.Port);
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var address = DccOffer.FormatAddress(await OwnAddressAsync());
            var what = offer.IsChat ? $"CHAT chat {address} {port}" : $"SEND \"{offer.FileName}\" {address} {port} {offer.Size}";
            await SendCtcpAsync(transfer.Nick, $"DCC {what} {offer.Token}");
            return (await AcceptPeerAsync(transfer, listener, ct)).GetStream();
        }, (stream, progress) => offer.IsChat ? RunChatAsync(transfer, stream) : DownloadAsync(transfer, stream, progress));
    }

    /// <summary>Sucht den Rest eines abgebrochenen Downloads und fragt den Absender, ob er dort weitermacht.</summary>
    /// <returns>Die Stelle, ab der der Absender sendet.</returns>
    private async Task<long> PrepareDownloadAsync(DccTransfer transfer, DccOffer offer, CancellationToken ct)
    {
        var length = PreparePartial(transfer);
        if (length == 0) return 0;

        transfer.Status = T("Frage nach Fortsetzung …");
        await SendCtcpAsync(transfer.Nick, $"DCC RESUME \"{offer.FileName}\" {offer.Port} {length} {offer.Token}".TrimEnd());
        try
        {
            var position = await transfer.ResumeAnswer.Task.WaitAsync(ResumeWait, ct);
            return position <= length ? position : throw new IOException(T("Der Absender will an einer falschen Stelle fortsetzen."));
        }
        catch (TimeoutException)
        {
            transfer.ResumeTimedOut = true; // Der Absender kennt das Verfahren wohl nicht, also von vorn.
            return 0;
        }
    }

    /// <summary>Legt die Zwischendatei eines Downloads fest.</summary>
    /// <returns>Wie viel davon schon da ist und fortgesetzt werden kann.</returns>
    private long PreparePartial(DccTransfer transfer)
    {
        Directory.CreateDirectory(Dcc.DownloadFolder);
        // Unter einem Zwischennamen speichern, damit halbe Dateien nicht wie fertige aussehen.
        // Er hängt von Netz, Absender und Größe ab, damit nur zusammenpasst, was zusammengehört.
        var origin = $"{_options.Host}\n{Features.Fold(transfer.Nick)}\n{transfer.Size}";
        var key = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(origin)))[..12];
        var partial = Path.Combine(Dcc.DownloadFolder, $"{transfer.FileName}.{key}.teil");
        // Dieselbe Datei läuft schon: nicht in dieselbe Zwischendatei schreiben.
        if (Transfers.Any(t => t != transfer && t.IsActive && t.PartialPath == partial)) partial = Path.Combine(Dcc.DownloadFolder, $"{transfer.FileName}.{Guid.NewGuid():N}.teil");
        transfer.PartialPath = partial;

        var existing = new FileInfo(partial);
        return existing.Exists && existing.Length < transfer.Size ? existing.Length : 0;
    }

    private async Task DownloadAsync(DccTransfer transfer, Stream stream, IProgress<long> progress)
    {
        var partial = transfer.PartialPath;
        using var receiving = CancellationTokenSource.CreateLinkedTokenSource(transfer.Cancellation);
        if (transfer.ResumeTimedOut) _ = CancelOnLateAnswerAsync();
        try
        {
            await using (var target = new FileStream(partial, FileMode.OpenOrCreate, FileAccess.Write))
            {
                target.SetLength(transfer.StartAt);
                target.Position = transfer.StartAt;
                transfer.Position = transfer.StartAt;
                await DccFile.ReceiveAsync(stream, target, transfer.Size, progress, receiving.Token);
            }
            MarkAsDownloaded(partial);
            transfer.Path = MoveToFreeName(partial, Path.Combine(Dcc.DownloadFolder, transfer.FileName));
        }
        catch
        {
            // Ohne Antwort auf RESUME ist unklar, welcher Teil der Datei angekommen ist.
            if (File.Exists(partial) && (transfer.ResumeTimedOut || new FileInfo(partial).Length == 0)) File.Delete(partial);
            if (transfer.ResumeTimedOut && transfer.ResumeAnswer.Task.IsCompleted && !transfer.Cancellation.IsCancellationRequested)
                throw new IOException(T("Der Absender hat zu spät geantwortet. Bitte die Datei noch einmal anbieten lassen."));
            throw;
        }

        // Nach einer späten Zusage fehlt der Anfang der Datei, der Download kann also nicht mehr vollständig werden.
        async Task CancelOnLateAnswerAsync()
        {
            try
            {
                await transfer.ResumeAnswer.Task.WaitAsync(receiving.Token);
                receiving.Cancel();
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException) { }
        }
    }

    // ---- Gemeinsam ----

    private async Task RunDccAsync(DccTransfer transfer, Func<CancellationToken, Task<Stream>> connect, Func<Stream, IProgress<long>, Task> run)
    {
        try
        {
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(transfer.Cancellation);
            wait.CancelAfter(DccWait);
            Stream stream;
            try { stream = await connect(wait.Token); }
            catch (OperationCanceledException) when (!transfer.Cancellation.IsCancellationRequested)
            {
                throw new TimeoutException(T("{0} hat nicht reagiert.", transfer.Nick));
            }

            using (stream)
            {
                transfer.State = DccState.Running;
                transfer.Status = transfer.StartAt > 0 ? T("Läuft, fortgesetzt") : T("Läuft");
                // Höchstens zehnmal pro Sekunde melden, sonst bremst die Anzeige die Übertragung.
                var last = 0L;
                var progress = new ImmediateProgress(position =>
                {
                    if (Environment.TickCount64 - last < 100 && position < transfer.Size) return;
                    last = Environment.TickCount64;
                    transfer.Position = position;
                });
                await run(stream, progress);
            }
            FinishDcc(transfer, DccState.Done, transfer.IsChat ? T("Beendet") : transfer.IsIncoming ? T("Gespeichert als {0}", Path.GetFileName(transfer.Path)) : T("Gesendet"));
        }
        catch (OperationCanceledException) when (transfer.Cancellation.IsCancellationRequested)
        {
            FinishDcc(transfer, DccState.Cancelled, T("Abgebrochen.") + ResumeHint(transfer));
        }
        catch (Exception ex) when (ex is IOException or SocketException or TimeoutException or UnauthorizedAccessException or OperationCanceledException or ArgumentException or InvalidOperationException)
        {
            ProblemLog.Error("DCC", ex);
            FinishDcc(transfer, DccState.Failed, ex is OperationCanceledException ? T("Zeitüberschreitung.") + ResumeHint(transfer) : ex.Message + ResumeHint(transfer));
        }
    }

    private static string ResumeHint(DccTransfer transfer) =>
        transfer.PartialPath.Length > 0 && File.Exists(transfer.PartialPath) ? T(" Wird die Datei erneut angeboten, geht es an dieser Stelle weiter.") : "";

    internal void FinishDcc(DccTransfer transfer, DccState state, string status)
    {
        transfer.State = state;
        transfer.Status = status;
        if (!transfer.IsChat) Info(Status, T("DCC {0} {1}: {2}: {3}", (transfer.IsIncoming ? T("von") : T("an")), transfer.Nick, transfer.FileName, status));
    }

    private async Task RunChatAsync(DccTransfer transfer, Stream stream)
    {
        using var chat = new DccChat(stream);
        var name = "=" + transfer.Nick; // Wie in mIRC, kann mit keinem echten Nick verwechselt werden.
        var window = Conversations.FirstOrDefault(c => c.Kind == ConversationKind.DccChat && Features.Same(c.Name, name)) ?? Create(ConversationKind.DccChat, name);
        window.Chat?.Dispose();
        window.Chat = chat;
        Info(window, _hasRelay
            ? T("DCC-Chat mit {0} ist offen. Er läuft über den Bouncer, zur Gegenseite unverschlüsselt.", transfer.Nick)
            : T("DCC-Chat mit {0} ist offen. Die Verbindung läuft direkt und ist nicht verschlüsselt.", transfer.Nick));
        ActivationRequested?.Invoke(window);
        try
        {
            await foreach (var line in chat.ReadAsync(transfer.Cancellation))
            {
                var isAction = line.StartsWith("\u0001ACTION ") && line.EndsWith('\u0001');
                window.Add(new(isAction ? LineKind.Action : LineKind.Message, transfer.Nick, isAction ? line[8..^1] : line));
            }
        }
        catch (Exception ex) when (ex is ObjectDisposedException or IOException) { } // Fenster geschlossen oder Leitung getrennt.
        finally
        {
            if (window.Chat == chat) window.Chat = null;
            if (Conversations.Contains(window)) Info(window, T("Der DCC-Chat ist beendet."));
        }
    }

    private Task SendCtcpAsync(string nick, string text) => SendAsync($"PRIVMSG {nick} :\u0001{text}\u0001");

    private static TcpListener Listen(int port)
    {
        var listener = new TcpListener(IPAddress.Any, port);
        listener.Start(1);
        return listener;
    }

    /// <summary>Am offenen Port kann sich jeder melden, deshalb zählt nur, wer zum Nick passt oder wen der Nutzer bestätigt.</summary>
    private async Task<TcpClient> AcceptPeerAsync(DccTransfer transfer, TcpListener listener, CancellationToken ct)
    {
        using (listener)
        {
            var refused = new HashSet<IPAddress>();
            while (true)
            {
                var client = await listener.AcceptTcpClientAsync(ct);
                try
                {
                    var address = ((IPEndPoint)client.Client.RemoteEndPoint!).Address;
                    if (!refused.Contains(address))
                    {
                        if (await IsHostOfAsync(transfer.Nick, address, ct) || (ConfirmDccPeer is { } confirm && await confirm(transfer, address, ct))) return client;
                        refused.Add(address);
                    }
                }
                catch (SocketException) { } // Schon wieder getrennt.
                catch
                {
                    client.Dispose();
                    throw;
                }
                client.Dispose();
            }
        }
    }

    private async Task<bool> IsHostOfAsync(string nick, IPAddress address, CancellationToken ct)
    {
        if (!_hosts.TryGetValue(Features.Fold(nick), out var host)) return false;
        if (IPAddress.TryParse(host, out var known)) return known.Equals(address);
        try { return (await Dns.GetHostAddressesAsync(host, AddressFamily.InterNetwork, ct).WaitAsync(TimeSpan.FromSeconds(5), ct)).Contains(address); }
        catch (Exception ex) when (ex is SocketException or TimeoutException or ArgumentException) { return false; } // Verschleierter Host.
    }

    private void RememberHost(IrcMessage m)
    {
        if (!m.IsFromUser) return;
        var key = Features.Fold(m.Nick!);
        // Nach einem Wechsel kann jemand anders den Nick tragen.
        if (m.Command is "NICK" or "QUIT") _hosts.Remove(key);
        else if (UserHost(m).Split('@') is [_, { Length: > 0 } host])
        {
            if (_hosts.Count > 5000) _hosts.Clear();
            _hosts[key] = host;
        }
    }

    /// <summary>Kennzeichnet eine Datei unter Windows als aus dem Internet, damit SmartScreen und Office davor warnen.</summary>
    internal static void MarkAsDownloaded(string path)
    {
        if (!OperatingSystem.IsWindows()) return;
        try { File.WriteAllText(path + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) { } // Zum Beispiel FAT kennt das nicht.
    }

    private async Task<TcpClient> ConnectAsync(IPAddress address, int port, CancellationToken ct)
    {
        if (!DccOffer.IsReachable(address) && !AllowLoopbackDcc) throw new ArgumentException(T("Die angegebene Adresse {0} ist nicht erreichbar.", address));
        var client = new TcpClient(address.AddressFamily);
        try
        {
            await client.ConnectAsync(address, port, ct);
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    /// <summary>Nimmt die eingestellte Adresse, sonst den Host, den der Server sieht, sonst die lokale Adresse.</summary>
    private async Task<IPAddress> OwnAddressAsync()
    {
        if (Dcc.Address.Length > 0)
            return IPAddress.TryParse(Dcc.Address, out var configured) ? configured : throw new ArgumentException(T("Die DCC-Adresse in den Einstellungen ist ungültig."));

        var host = _hostMask[(_hostMask.LastIndexOf('@') + 1)..];
        if (host.Length > 0)
        {
            try
            {
                var found = await Dns.GetHostAddressesAsync(host, AddressFamily.InterNetwork).WaitAsync(TimeSpan.FromSeconds(5));
                if (found.FirstOrDefault(a => DccOffer.IsReachable(a) || AllowLoopbackDcc) is { } address) return address;
            }
            catch (Exception ex) when (ex is SocketException or TimeoutException or ArgumentException) { } // Verschleierter Host.
        }
        return _connection?.LocalAddress ?? throw new InvalidOperationException(T("Deine öffentliche Adresse ist unbekannt. Trage sie in den Einstellungen unter DCC ein."));
    }

    private static string MoveToFreeName(string source, string target)
    {
        var name = Path.Combine(Path.GetDirectoryName(target)!, Path.GetFileNameWithoutExtension(target));
        for (var i = 0; ; i++)
        {
            var candidate = i == 0 ? target : $"{name} ({i}){Path.GetExtension(target)}";
            if (File.Exists(candidate)) continue;
            File.Move(source, candidate);
            return candidate;
        }
    }

    private static string NewToken() => Random.Shared.Next(1, int.MaxValue).ToString();

    /// <summary>Anders als Progress&lt;T&gt; ohne Umweg über den Kontext, der Aufruf kommt bereits von dort.</summary>
    private sealed class ImmediateProgress(Action<long> report) : IProgress<long>
    {
        public void Report(long value) => report(value);
    }
}

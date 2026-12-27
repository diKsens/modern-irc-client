using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace IrcClient.Core;

public enum DccState { Offered, Waiting, Running, Done, Failed, Cancelled }

/// <summary>Einstellungen für direkte Verbindungen.</summary>
/// <param name="Port">Freigegebener Port oder 0. Ohne Port verbindet sich dieser Client zur Gegenseite (passives DCC).</param>
/// <param name="Address">Öffentliche IPv4-Adresse oder leer, um sie automatisch zu ermitteln.</param>
public sealed record DccOptions(string DownloadFolder, int Port = 0, string Address = "");

/// <summary>Das Angebot aus einer CTCP-Nachricht DCC SEND oder DCC CHAT.</summary>
internal sealed record DccOffer(bool IsChat, string FileName, IPAddress Address, int Port, long Size, string Token)
{
    public bool IsPassive => Port == 0;

    public static DccOffer? Parse(string argument)
    {
        var (kind, file, fields) = Split(argument);
        var isChat = kind.Equals("CHAT", StringComparison.OrdinalIgnoreCase);
        if ((!isChat && !kind.Equals("SEND", StringComparison.OrdinalIgnoreCase)) || fields.Length < 2) return null;
        if (ParseAddress(fields[0]) is not { } address || !int.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out var port)) return null;
        if (port is not 0 and (< 1024 or > 65535)) return null; // Angebote auf Systemdienste nicht annehmen.

        long size = 0;
        if (!isChat && (fields.Length < 3 || !long.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out size))) return null;
        var token = fields.ElementAtOrDefault(isChat ? 2 : 3) ?? "";
        return port == 0 && token.Length == 0 ? null : new(isChat, isChat ? "" : SafeFileName(file), address, port, size, token);
    }

    /// <summary>Zerlegt eine DCC-Anfrage in Art, Dateiname (auch in Anführungszeichen) und die übrigen Felder.</summary>
    internal static (string Kind, string File, string[] Fields) Split(string argument)
    {
        var (kind, rest) = Next(argument);
        string file;
        if (rest.StartsWith('"') && rest.IndexOf('"', 1) is > 0 and var quote)
        {
            file = rest[1..quote];
            rest = rest[(quote + 1)..].TrimStart();
        }
        else (file, rest) = Next(rest);
        return (kind.ToUpperInvariant(), file, rest.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private static (string First, string Remainder) Next(string text)
    {
        text = text.TrimStart();
        var space = text.IndexOf(' ');
        return space < 0 ? (text, "") : (text[..space], text[(space + 1)..].TrimStart());
    }

    private static IPAddress? ParseAddress(string text)
    {
        if (uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
        {
            var bytes = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(bytes, number);
            return new IPAddress(bytes);
        }
        return text.Contains(':') && IPAddress.TryParse(text, out var address) ? address : null;
    }

    public static string FormatAddress(IPAddress address) => address.AddressFamily == AddressFamily.InterNetwork
        ? BinaryPrimitives.ReadUInt32BigEndian(address.GetAddressBytes()).ToString(CultureInfo.InvariantCulture)
        : address.ToString();

    /// <summary>Der Name kommt vom Absender und darf weder Ordner noch Sonderzeichen enthalten.</summary>
    public static string SafeFileName(string name)
    {
        name = name[(name.LastIndexOfAny(['/', '\\']) + 1)..];
        var safe = string.Concat(name.Select(c => char.IsControl(c) || "<>:\"|?*".Contains(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format ? '_' : c)).Trim(' ', '.');
        if (safe.Length > 150) safe = safe[..100] + safe[^50..];
        var stem = safe.Split('.')[0].ToLowerInvariant();
        var reserved = stem is "" or "con" or "prn" or "aux" or "nul" || (stem.Length == 4 && stem[..3] is "com" or "lpt");
        return reserved ? "_" + safe : safe;
    }

    /// <summary>Verbindungen zum eigenen Rechner oder an Gruppenadressen ergeben nie eine echte Übertragung.</summary>
    public static bool IsReachable(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any) || address.IsIPv6LinkLocal || address.IsIPv6Multicast) return false;
        var bytes = address.GetAddressBytes();
        return bytes.Length != 4 || (bytes[0] is not (0 or 127 or >= 224) && !(bytes[0] == 169 && bytes[1] == 254));
    }
}

/// <summary>
/// DCC RESUME (der Empfänger möchte ab einer Stelle weitermachen) oder DCC ACCEPT (der Absender stimmt zu).
/// Der Dateiname wird nicht verglichen, weil manche Clients dort nur einen Platzhalter senden. Es zählen Port und Token.
/// </summary>
internal sealed record DccResume(bool IsAccept, int Port, long Position, string Token)
{
    public static DccResume? Parse(string argument)
    {
        var (kind, _, fields) = DccOffer.Split(argument);
        if (kind is not ("RESUME" or "ACCEPT") || fields.Length < 2) return null;
        if (!int.TryParse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture, out var port)
            || !long.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out var position)) return null;
        return new(kind == "ACCEPT", port, position, fields.ElementAtOrDefault(2) ?? "");
    }

    /// <summary>Bei passivem DCC ist der Port 0 und nur das Token eindeutig.</summary>
    public bool Matches(int port, string token) => Port == port && (port != 0 || Token == token);
}

/// <summary>Eine Dateiübertragung oder ein Chatangebot. Eigenschaften ändern sich nur im UI-Kontext.</summary>
public sealed class DccTransfer : Observable
{
    private readonly CancellationTokenSource _cancel = new();
    private DccState _state;
    private long _position;
    private string _status = "";

    internal DccTransfer(IrcSession session, string nick, bool isIncoming, bool isChat, string fileName, long size)
    {
        Session = session;
        Nick = nick;
        IsIncoming = isIncoming;
        IsChat = isChat;
        FileName = fileName;
        Size = size;
    }

    public IrcSession Session { get; }
    public string Nick { get; }
    public bool IsIncoming { get; }
    public bool IsChat { get; }
    public string FileName { get; }
    public long Size { get; }
    /// <summary>Zielpfad oder Quelldatei.</summary>
    public string Path { get; internal set; } = "";

    public DccState State { get => _state; internal set => Set(ref _state, value); }
    public long Position { get => _position; internal set => Set(ref _position, value); }
    public string Status { get => _status; internal set => Set(ref _status, value); }

    internal DccOffer? Offer { get; init; }
    /// <summary>Die Nummer des Angebots beim Bouncer, wenn die Übertragung über sein Relais läuft.</summary>
    internal long? RelayOffer { get; init; }
    internal string Token { get; init; } = "";
    /// <summary>Wird gesetzt, sobald die Gegenseite bei passivem DCC ihre Adresse nennt.</summary>
    internal TaskCompletionSource<DccOffer> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    /// <summary>Der Port, auf dem ein eigenes Angebot wartet, 0 bei passivem DCC.</summary>
    internal int Port { get; init; }
    /// <summary>Ab dieser Stelle wird gesendet, wenn der Empfänger den Anfang schon hat.</summary>
    internal long StartAt { get; set; }
    /// <summary>Die Stelle, ab der der Absender nach DCC RESUME weitermacht.</summary>
    internal TaskCompletionSource<long> ResumeAnswer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    /// <summary>Der Absender hat nicht rechtzeitig auf DCC RESUME geantwortet, deshalb begann der Download von vorn.</summary>
    internal bool ResumeTimedOut { get; set; }
    /// <summary>Die unvollständige Datei, in die gerade geschrieben wird.</summary>
    internal string PartialPath { get; set; } = "";
    internal CancellationToken Cancellation => _cancel.Token;
    internal bool IsActive => State is DccState.Offered or DccState.Waiting or DccState.Running;

    public Task AcceptAsync() => Session.AcceptDccAsync(this);

    public void Cancel()
    {
        if (!IsActive) return;
        _cancel.Cancel();
        if (State == DccState.Offered) Session.FinishDcc(this, DccState.Cancelled, T("Abgelehnt"));
    }
}

/// <summary>Überträgt Dateien nach dem DCC-Verfahren: Rohdaten, der Empfänger bestätigt die Gesamtzahl mit 4 Bytes.</summary>
internal static class DccFile
{
    private const int BufferSize = 64 * 1024;
    private static readonly TimeSpan IdleLimit = TimeSpan.FromSeconds(60);

    public static async Task SendAsync(Stream network, Stream file, IProgress<long> progress, CancellationToken ct)
    {
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var start = file.Position;
        var acknowledged = ReadAcknowledgementsAsync(network, file.Length, start, idle.Token);
        var buffer = new byte[BufferSize];
        var sent = start;
        int read;
        while ((read = await file.ReadAsync(buffer, ct)) > 0)
        {
            idle.CancelAfter(IdleLimit);
            await network.WriteAsync(buffer.AsMemory(0, read), idle.Token);
            progress.Report(sent += read);
        }
        await network.FlushAsync(ct);
        // Zu früh zu schließen würde bei manchen Empfängern die letzten Daten verwerfen.
        idle.CancelAfter(IdleLimit);
        await acknowledged;
    }

    private static async Task ReadAcknowledgementsAsync(Stream network, long total, long start, CancellationToken ct)
    {
        var buffer = new byte[4];
        uint? last = null;
        while (await network.ReadAtLeastAsync(buffer, 4, throwOnEndOfStream: false, ct) == 4)
        {
            last = BinaryPrimitives.ReadUInt32BigEndian(buffer);
            if (last == (uint)total) return;
        }
        // Manche Empfänger zählen nach einer Fortsetzung nur die neuen Bytes.
        if (last == (uint)(total - start)) return;
        throw new IOException(T("Der Empfänger hat die Übertragung beendet."));
    }

    /// <summary>Schreibt ab der aktuellen Stelle von <paramref name="file"/> weiter, bis <paramref name="size"/> erreicht ist.</summary>
    public static async Task ReceiveAsync(Stream network, Stream file, long size, IProgress<long> progress, CancellationToken ct)
    {
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var buffer = new byte[BufferSize];
        var acknowledgement = new byte[4];
        var received = file.Position;
        while (received < size)
        {
            idle.CancelAfter(IdleLimit);
            // Nie mehr lesen als angekündigt, sonst könnte der Absender den Datenträger füllen.
            var read = await network.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, size - received)), idle.Token);
            if (read == 0) throw new IOException(T("Der Absender hat die Übertragung vorzeitig beendet."));
            await file.WriteAsync(buffer.AsMemory(0, read), ct);
            received += read;
            BinaryPrimitives.WriteUInt32BigEndian(acknowledgement, (uint)received);
            await network.WriteAsync(acknowledgement, idle.Token);
            progress.Report(received);
        }
    }
}

/// <summary>Ein offener DCC-Chat. Läuft direkt zwischen beiden Rechnern und ist nicht verschlüsselt.</summary>
internal sealed class DccChat(Stream stream) : IDisposable
{
    private const int MaxLine = 4096;
    private readonly Stream _stream = stream;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public async Task SendAsync(string line)
    {
        await _lock.WaitAsync();
        try { await _stream.WriteAsync(Encoding.UTF8.GetBytes(line.ReplaceLineEndings(" ") + "\n")); }
        finally { _lock.Release(); }
    }

    public async IAsyncEnumerable<string> ReadAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var buffer = new byte[MaxLine];
        var filled = 0;
        while (true)
        {
            var read = await _stream.ReadAsync(buffer.AsMemory(filled), ct);
            if (read == 0) yield break;
            filled += read;
            var start = 0;
            int end;
            while ((end = Array.IndexOf(buffer, (byte)'\n', start, filled - start)) >= 0)
            {
                yield return IrcConnection.Decode(buffer.AsSpan(start, end - start).TrimEnd((byte)'\r'));
                start = end + 1;
            }
            filled -= start;
            Buffer.BlockCopy(buffer, start, buffer, 0, filled);
            if (filled < buffer.Length) continue;
            yield return IrcConnection.Decode(buffer); // Überlange Zeilen teilen statt den Speicher zu füllen.
            filled = 0;
        }
    }

    public void Dispose() => _stream.Dispose();
}

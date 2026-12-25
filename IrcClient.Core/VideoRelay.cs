using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace IrcClient.Core;

/// <summary>
/// Reicht ein Video aus dem Netz an die Videobibliothek auf demselben Rechner weiter. Die Bibliothek würde sonst selbst Weiterleitungen
/// folgen, auch ins Heimnetz, und Wiedergabelisten mit weiteren Adressen öffnen. So gilt der Schutz der Vorschau auch beim Abspielen.
/// </summary>
public sealed class VideoRelay : IDisposable
{
    private const int MaxHeader = 16 * 1024, MagicLength = 12;

    private readonly Func<RangeHeaderValue?, CancellationToken, Task<HttpResponseMessage>> _open;
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    // Andere Programme auf dem Rechner sollen den Weg nicht erraten können.
    private readonly string _path = "/" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

    internal VideoRelay(Func<RangeHeaderValue?, CancellationToken, Task<HttpResponseMessage>> open)
    {
        _open = open;
        _listener.Start();
        Address = new($"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}{_path}");
        _ = Task.Run(AcceptAsync);
    }

    /// <summary>Die Adresse für die Videobibliothek. Sie gilt bis <see cref="Dispose"/>.</summary>
    public Uri Address { get; }

    private async Task AcceptAsync()
    {
        while (true)
        {
            try { _ = ServeAsync(await _listener.AcceptTcpClientAsync(_stop.Token)); }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException or InvalidOperationException) { return; }
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                var network = client.GetStream();
                var lines = (await ReadHeaderAsync(network)).Split("\r\n");
                if (lines[0].Split(' ') is not [var method and ("GET" or "HEAD"), var path, ..] || path != _path)
                {
                    await AnswerAsync(network, "404 Not Found");
                    return;
                }
                var wanted = lines.FirstOrDefault(l => l.StartsWith("Range:", StringComparison.OrdinalIgnoreCase))?[6..].Trim();
                var range = RangeHeaderValue.TryParse(wanted, out var parsed) && parsed.Ranges.Count == 1 ? parsed : null;

                HttpResponseMessage response;
                try { response = await _open(range, _stop.Token); }
                catch (HttpRequestException)
                {
                    await AnswerAsync(network, "502 Bad Gateway");
                    return;
                }
                using (response) await ForwardAsync(network, response, method == "HEAD");
            }
            catch (Exception ex) when (ex is IOException or HttpRequestException or SocketException or OperationCanceledException or ObjectDisposedException or InvalidDataException) { } // Eine Seite hat aufgelegt.
        }
    }

    private async Task ForwardAsync(NetworkStream network, HttpResponseMessage response, bool headOnly)
    {
        await using var source = await response.Content.ReadAsStreamAsync(_stop.Token);
        var start = new byte[MagicLength];
        var filled = 0;
        var content = response.Content.Headers;
        // Nur der Anfang entscheidet, als was die Bibliothek die Datei liest.
        if (!headOnly && (content.ContentRange?.From ?? 0) < MagicLength)
        {
            filled = await source.ReadAtLeastAsync(start, MagicLength, throwOnEndOfStream: false, _stop.Token);
            if (content.ContentRange?.From is > 0 || !IsVideo(start.AsSpan(0, filled)))
            {
                await AnswerAsync(network, "415 Unsupported Media Type");
                return;
            }
        }

        var header = new StringBuilder(response.StatusCode == HttpStatusCode.PartialContent ? "HTTP/1.1 206 Partial Content\r\n" : "HTTP/1.1 200 OK\r\n");
        header.Append("Content-Type: video/mp4\r\nConnection: close\r\n");
        if (content.ContentLength is { } length) header.Append($"Content-Length: {length}\r\n");
        if (content.ContentRange is { } sent) header.Append($"Content-Range: {sent}\r\n");
        if (response.Headers.AcceptRanges.Contains("bytes") || content.ContentRange is not null) header.Append("Accept-Ranges: bytes\r\n");
        await network.WriteAsync(Encoding.ASCII.GetBytes(header.Append("\r\n").ToString()), _stop.Token);
        if (headOnly) return;
        await network.WriteAsync(start.AsMemory(0, filled), _stop.Token);
        await source.CopyToAsync(network, _stop.Token);
    }

    /// <summary>MP4 und QuickTime, WebM und Matroska oder Ogg. Wiedergabelisten und alles andere nicht.</summary>
    internal static bool IsVideo(ReadOnlySpan<byte> data) => data.Length == MagicLength
        && (data.StartsWith((ReadOnlySpan<byte>)[0x1A, 0x45, 0xDF, 0xA3]) || data.StartsWith("OggS"u8)
            || (data[0] == 0 && Encoding.ASCII.GetString(data[4..8]) is "ftyp" or "moov" or "mdat" or "wide" or "free" or "skip"));

    private static async Task<string> ReadHeaderAsync(NetworkStream network)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var buffer = new byte[MaxHeader];
        var filled = 0;
        while (filled < buffer.Length)
        {
            var read = await network.ReadAsync(buffer.AsMemory(filled), limit.Token);
            if (read == 0) break;
            filled += read;
            if (buffer.AsSpan(0, filled).IndexOf("\r\n\r\n"u8) is >= 0 and var end) return Encoding.ASCII.GetString(buffer, 0, end);
        }
        throw new InvalidDataException(T("Keine gültige Anfrage."));
    }

    private Task AnswerAsync(NetworkStream network, string status) =>
        network.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"), _stop.Token).AsTask();

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Dispose();
    }
}

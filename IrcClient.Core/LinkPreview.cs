using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace IrcClient.Core;

public enum PreviewKind { Image, Video, Page, Text }

/// <summary>Welche Arten von Vorschau der Nutzer sehen möchte.</summary>
public readonly record struct PreviewChoice(bool Images, bool Videos, bool Pages)
{
    public static PreviewChoice All { get; } = new(true, true, true);

    public static PreviewChoice operator |(PreviewChoice a, PreviewChoice b) => new(a.Images || b.Images, a.Videos || b.Videos, a.Pages || b.Pages);

    public bool Includes(PreviewKind kind) => kind switch { PreviewKind.Image => Images, PreviewKind.Video => Videos, _ => Pages };

    /// <summary>YouTube zählt als Video, auch wenn es technisch eine Seite ist.</summary>
    public bool Allows(Preview preview) => preview.Kind switch
    {
        PreviewKind.Image => Images,
        PreviewKind.Video => Videos,
        _ => LinkPreviewLoader.IsYouTube(preview.Link) ? Videos : Pages,
    };

    /// <summary>Ob sich das Laden lohnt. Erkennt abgewählte Arten schon am Link, damit dafür keine Verbindung entsteht.</summary>
    public bool MayLoad(Uri link)
    {
        if (LinkPreviewLoader.IsYouTube(link)) return Videos;
        return Path.GetExtension(link.AbsolutePath).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" or ".png" or ".gif" or ".webp" => Images,
            ".mp4" or ".webm" or ".mov" or ".mkv" or ".m4v" => Videos,
            _ => Images || Videos || Pages,
        };
    }
}

/// <summary>Was zu einem Link angezeigt wird.</summary>
/// <param name="Link">Der Link aus der Nachricht.</param>
/// <param name="Media">Bei Videos die Adresse der Videodatei nach allen Weiterleitungen, sonst null.</param>
/// <param name="Image">Geprüfte Bilddaten oder null.</param>
public sealed record Preview(PreviewKind Kind, Uri Link, string Site, string Title, string Description, byte[]? Image, int Width, int Height, Uri? Media = null, string Text = "", bool Truncated = false);

/// <param name="Preview">Die Vorschau oder null, wenn es keine gibt.</param>
/// <param name="NotListed">Der Link führt zu etwas, das nicht auf der Whitelist steht. Nach einer Zustimmung könnte es trotzdem laden.</param>
public readonly record struct PreviewResult(Preview? Preview, bool NotListed = false);

/// <summary>
/// Lädt Vorschauen zu Links. Die Links stammen von Fremden, deshalb gibt es keine Verbindungen in private Netze,
/// feste Obergrenzen für Datenmenge, Zeit und Bildgröße und nur bekannte Bildformate.
/// </summary>
public sealed partial class LinkPreviewLoader : IDisposable
{
    private const int MaxImageBytes = 10 * 1024 * 1024, MaxPageBytes = 512 * 1024, MaxRedirects = 5, CacheSize = 60;
    private const long MaxPixels = 40_000_000;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(12);

    private readonly HttpClient _http;
    private readonly SemaphoreSlim _parallel = new(4);
    private readonly Dictionary<(Uri, PreviewWhitelist?), Task<PreviewResult>> _cache = [];
    private readonly Queue<(Uri, PreviewWhitelist?)> _order = new();

    /// <param name="allowPrivate">Nur für Tests: erlaubt Adressen auf dem eigenen Rechner.</param>
    /// <param name="route">Gibt bei jeder neuen Verbindung an, ob sie über einen Umweg (den Bouncer) läuft, sonst null. Kommt von beliebigen Threads.</param>
    public LinkPreviewLoader(bool allowPrivate = false, Func<Func<string, int, CancellationToken, Task<Stream>>?>? route = null)
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false, // Weiterleitungen einzeln prüfen.
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(6),
            MaxResponseHeadersLength = 32,
            // Nach einem Wechsel des Weges sollen alte Verbindungen nicht lange weiterleben.
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(15),
        };
        // Erst nach der Namensauflösung prüfen, sonst könnte ein fremder Name auf den eigenen Router zeigen.
        // Ein Systemproxy würde die Prüfung umgehen, deshalb wird direkt verbunden.
        handler.UseProxy = false;
        handler.ConnectCallback = async (context, ct) =>
        {
            // Über den Bouncer: Er löst den Namen auf und prüft die Adresse. Schlägt das fehl, wird nicht direkt verbunden.
            if (route?.Invoke() is { } tunnel) return new TunnelStream(await tunnel(context.DnsEndPoint.Host, context.DnsEndPoint.Port, ct));

            var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, ct);
            var allowed = addresses.Where(a => allowPrivate || IsPublic(a)).ToArray();
            if (allowed.Length == 0) throw new HttpRequestException(T("Die Adresse liegt in einem privaten Netz."));
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(allowed, context.DnsEndPoint.Port, ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        };
        _http = new HttpClient(handler) { Timeout = Timeout };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; ModernIrcClient)");
        _http.DefaultRequestHeaders.AcceptLanguage.ParseAdd("de,en;q=0.7");
    }

    /// <summary>
    /// Verdeckt, dass die Leitung zum Bouncer selbst verschlüsselt ist. Bekommt <see cref="SocketsHttpHandler"/> einen
    /// <see cref="System.Net.Security.SslStream"/>, hält er die Verbindung für schon gesichert und baut bei https kein
    /// TLS zur Webseite mehr auf.
    /// </summary>
    private sealed class TunnelStream(Stream inner) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanWrite => inner.CanWrite;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => inner.ReadAsync(buffer, ct);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => inner.ReadAsync(buffer, offset, count, ct);
        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) => inner.WriteAsync(buffer, ct);
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken ct) => inner.WriteAsync(buffer, offset, count, ct);
        public override void Flush() => inner.Flush();
        public override Task FlushAsync(CancellationToken ct) => inner.FlushAsync(ct);

        protected override void Dispose(bool disposing)
        {
            if (disposing) inner.Dispose();
            base.Dispose(disposing);
        }
    }

    /// <summary>Der erste Link einer Nachricht, zu dem eine Vorschau sinnvoll ist.</summary>
    public static Uri? FindLink(string text) => !text.Contains("://") ? null
        : IrcText.Parse(text).Select(s => s.Link).FirstOrDefault(l => l is { Host.Length: > 0, UserInfo: "" });

    /// <summary>Lädt eine Vorschau. Muss immer vom selben Thread aufgerufen werden.</summary>
    /// <param name="whitelist">Begrenzt alle Verbindungen auf diese Seiten, auch bei Weiterleitungen. Null, wenn der Nutzer zugestimmt hat.</param>
    public Task<PreviewResult> LoadAsync(Uri link, PreviewWhitelist? whitelist = null)
    {
        var key = (link, whitelist);
        if (_cache.TryGetValue(key, out var known)) return known;
        if (_order.Count >= CacheSize) _cache.Remove(_order.Dequeue());
        _order.Enqueue(key);
        return _cache[key] = Task.Run(() => LoadCoreAsync(link, whitelist));
    }

    /// <summary>Öffnet einen geprüften Weg, über den die Videobibliothek das Video abspielt.</summary>
    public VideoRelay Relay(Uri media) => new((range, ct) => OpenAsync(media, whitelist: null, ct, range));

    private async Task<PreviewResult> LoadCoreAsync(Uri link, PreviewWhitelist? whitelist)
    {
        await _parallel.WaitAsync();
        try
        {
            using var limit = new CancellationTokenSource(Timeout);
            return new(await LoadAsync(link, whitelist, limit.Token));
        }
        catch (NotListedException) { return new(null, NotListed: true); }
        // Alles daran stammt von Fremden: Eine Vorschau darf fehlen, aber nie den Client beenden.
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return default;
        }
        finally { _parallel.Release(); }
    }

    private sealed class NotListedException() : HttpRequestException(T("Steht nicht auf der Whitelist."));

    private async Task<Preview?> LoadAsync(Uri link, PreviewWhitelist? whitelist, CancellationToken ct)
    {
        if (YouTubeId(link) is { } id)
        {
            var title = "";
            try
            {
                var (_, info) = await DownloadAsync(new($"https://www.youtube.com/oembed?format=json&url=https://www.youtube.com/watch?v={id}"), MaxPageBytes, whitelist, ct);
                using var json = System.Text.Json.JsonDocument.Parse(info);
                title = json.RootElement.GetProperty("title").GetString() ?? "";
            }
            catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or KeyNotFoundException or InvalidDataException) { } // Geht auch ohne Titel.
            var picture = await TryImageAsync(new($"https://i.ytimg.com/vi/{id}/hqdefault.jpg"), whitelist, ct);
            return new(PreviewKind.Page, link, "YouTube", Clean(title, 200), "", picture?.Data, picture?.Width ?? 0, picture?.Height ?? 0);
        }

        if (TextPreview.RawAddress(link) is { } raw)
        {
            try
            {
                using var direct = await OpenAsync(raw, whitelist, ct);
                if (await ReadTextAsync(link, direct, whitelist, ct) is { } found) return found;
            }
            catch (HttpRequestException ex) when (ex is not NotListedException) { } // Dann eben der Link selbst.
        }

        using var response = await OpenAsync(link, whitelist, ct);
        var final = response.RequestMessage!.RequestUri!;
        var type = response.Content.Headers.ContentType?.MediaType?.ToLowerInvariant() ?? "";
        PreviewKind? kind = IsVideo(type, final) ? PreviewKind.Video : type.StartsWith("image/") ? PreviewKind.Image
            : type is "text/html" or "application/xhtml+xml" ? PreviewKind.Page : null;
        if (kind is null) return await ReadTextAsync(link, response, whitelist, ct);
        if (whitelist?.Find(final).Includes(kind.Value) == false) throw new NotListedException();
        if (kind == PreviewKind.Video)
            return new(PreviewKind.Video, link, final.Host, FileName(final), FormatSize(response.Content.Headers.ContentLength), null, 0, 0, final);
        if (kind == PreviewKind.Image)
            return Check(await ReadAsync(response, MaxImageBytes, truncate: false, ct)) is { } image
                ? new(PreviewKind.Image, link, final.Host, FileName(final), "", image.Data, image.Width, image.Height) : null;

        var bytes = await ReadAsync(response, MaxPageBytes, truncate: true, ct);
        var page = ParsePage(Decode(bytes, response.Content.Headers.ContentType?.CharSet));
        if (page.Title.Length == 0) return null;
        var thumbnail = Uri.TryCreate(final, page.Image, out var address) && page.Image.Length > 0 ? await TryImageAsync(address, whitelist, ct) : null;
        return new(PreviewKind.Page, link, page.Site.Length > 0 ? page.Site : final.Host, page.Title, page.Description, thumbnail?.Data, thumbnail?.Width ?? 0, thumbnail?.Height ?? 0);
    }

    /// <summary>Die Antwort als Text, oder null, wenn es keiner ist. Gelesen wird höchstens <see cref="TextPreview.MaxBytes"/>.</summary>
    private static async Task<Preview?> ReadTextAsync(Uri link, HttpResponseMessage response, PreviewWhitelist? whitelist, CancellationToken ct)
    {
        var final = response.RequestMessage!.RequestUri!;
        var type = response.Content.Headers.ContentType?.MediaType?.ToLowerInvariant() ?? "";
        var extension = TextPreview.Extension(final) is { Length: > 0 } own ? own : TextPreview.Extension(link);
        // Manche Server liefern Textdateien ohne brauchbare Angabe aus, dann zählt die Endung.
        if (!TextPreview.IsTextType(type) && !(type is "application/octet-stream" or "" && extension.Length > 0)) return null;
        // Texte zählen in der Whitelist zu den Webseiten.
        if (whitelist?.Find(final).Includes(PreviewKind.Text) == false) throw new NotListedException();
        var truncated = response.Content.Headers.ContentLength > TextPreview.MaxBytes;
        var bytes = await ReadAsync(response, TextPreview.MaxBytes + 1, truncate: true, ct);
        if (bytes.Length > TextPreview.MaxBytes) (truncated, bytes) = (true, bytes[..TextPreview.MaxBytes]);
        if (TextPreview.Decode(bytes, response.Content.Headers.ContentType?.CharSet) is not { } text) return null;
        if (extension.Length == 0 && type == "text/markdown") extension = "md";
        return new(PreviewKind.Text, link, final.Host, FileName(link), extension, null, 0, 0, Text: text, Truncated: truncated);
    }

    private async Task<CheckedImage?> TryImageAsync(Uri address, PreviewWhitelist? whitelist, CancellationToken ct)
    {
        try
        {
            var (_, data) = await DownloadAsync(address, MaxImageBytes, whitelist, ct);
            return Check(data);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException) { return null; }
    }

    private async Task<(Uri Final, byte[] Data)> DownloadAsync(Uri address, int limit, PreviewWhitelist? whitelist, CancellationToken ct)
    {
        using var response = await OpenAsync(address, whitelist, ct);
        return (response.RequestMessage!.RequestUri!, await ReadAsync(response, limit, truncate: false, ct));
    }

    private async Task<HttpResponseMessage> OpenAsync(Uri address, PreviewWhitelist? whitelist, CancellationToken ct, RangeHeaderValue? range = null)
    {
        for (var hop = 0; hop <= MaxRedirects; hop++)
        {
            if (address.Scheme != Uri.UriSchemeHttp && address.Scheme != Uri.UriSchemeHttps) throw new HttpRequestException(T("Kein Weblink."));
            if (whitelist?.Lists(address) == false) throw new NotListedException();
            var request = new HttpRequestMessage(HttpMethod.Get, address);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("*/*"));
            if (range is not null) request.Headers.Range = range;
            var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } next)
            {
                response.Dispose();
                address = new Uri(address, next);
                continue;
            }
            if (response.IsSuccessStatusCode) return response;
            response.Dispose();
            throw new HttpRequestException(T("Status {0}", (int)response.StatusCode));
        }
        throw new HttpRequestException(T("Zu viele Weiterleitungen."));
    }

    private static async Task<byte[]> ReadAsync(HttpResponseMessage response, int limit, bool truncate, CancellationToken ct)
    {
        if (!truncate && response.Content.Headers.ContentLength > limit) throw new InvalidDataException(T("Zu groß."));
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var result = new MemoryStream();
        var buffer = new byte[32 * 1024];
        int read;
        while ((read = await stream.ReadAsync(buffer, ct)) > 0)
        {
            // Nach dem Entpacken zählen, damit eine kleine komprimierte Antwort den Speicher nicht füllt.
            if (result.Length + read > limit)
            {
                if (truncate)
                {
                    result.Write(buffer, 0, (int)(limit - result.Length));
                    break;
                }
                throw new InvalidDataException(T("Zu groß."));
            }
            result.Write(buffer, 0, read);
        }
        return result.ToArray();
    }

    // ---- Auswerten ----

    internal sealed record CheckedImage(byte[] Data, int Width, int Height);

    /// <summary>Liest Format und Maße aus dem Dateikopf, damit riesige oder unbekannte Bilder gar nicht erst entpackt werden.</summary>
    internal static CheckedImage? Check(byte[] data)
    {
        var (width, height) = Measure(data);
        return width > 0 && height > 0 && (long)width * height <= MaxPixels ? new(data, width, height) : null;
    }

    private static (int Width, int Height) Measure(ReadOnlySpan<byte> d)
    {
        if (d.Length < 30) return default;
        if (d.StartsWith("\x89PNG\r\n\x1a\n"u8) || (d[0] == 0x89 && d[1..4].SequenceEqual("PNG"u8)))
            return (BinaryPrimitives.ReadInt32BigEndian(d[16..]), BinaryPrimitives.ReadInt32BigEndian(d[20..]));
        if (d.StartsWith("GIF8"u8))
            return (BinaryPrimitives.ReadUInt16LittleEndian(d[6..]), BinaryPrimitives.ReadUInt16LittleEndian(d[8..]));
        if (d.StartsWith("RIFF"u8) && d[8..12].SequenceEqual("WEBP"u8))
        {
            if (d[12..16].SequenceEqual("VP8X"u8)) return (1 + (d[24] | d[25] << 8 | d[26] << 16), 1 + (d[27] | d[28] << 8 | d[29] << 16));
            if (d[12..16].SequenceEqual("VP8 "u8)) return (BinaryPrimitives.ReadUInt16LittleEndian(d[26..]) & 0x3FFF, BinaryPrimitives.ReadUInt16LittleEndian(d[28..]) & 0x3FFF);
            if (d[12..16].SequenceEqual("VP8L"u8) && BinaryPrimitives.ReadUInt32LittleEndian(d[21..]) is var bits) return (1 + (int)(bits & 0x3FFF), 1 + (int)(bits >> 14 & 0x3FFF));
            return default;
        }
        if (d[0] != 0xFF || d[1] != 0xD8) return default;
        for (var i = 2; i + 9 < d.Length;)
        {
            if (d[i] != 0xFF) return default;
            var marker = d[i + 1];
            if (marker == 0xFF) { i++; continue; }
            if (marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
                return (BinaryPrimitives.ReadUInt16BigEndian(d[(i + 7)..]), BinaryPrimitives.ReadUInt16BigEndian(d[(i + 5)..]));
            i += 2 + BinaryPrimitives.ReadUInt16BigEndian(d[(i + 2)..]);
        }
        return default;
    }

    [GeneratedRegex(@"<meta\s[^>]{1,4000}>", RegexOptions.IgnoreCase, 500)]
    private static partial Regex MetaPattern();

    [GeneratedRegex(@"([a-z:_-]+)\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s""'>]+))", RegexOptions.IgnoreCase, 500)]
    private static partial Regex AttributePattern();

    [GeneratedRegex(@"<title[^>]*>([^<]{1,1000})", RegexOptions.IgnoreCase, 500)]
    private static partial Regex TitlePattern();

    internal static (string Site, string Title, string Description, string Image) ParsePage(string html)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match meta in MetaPattern().Matches(html))
        {
            string? key = null, content = null;
            foreach (Match attribute in AttributePattern().Matches(meta.Value))
            {
                var value = WebUtility.HtmlDecode(attribute.Groups[2].Value + attribute.Groups[3].Value + attribute.Groups[4].Value);
                switch (attribute.Groups[1].Value.ToLowerInvariant())
                {
                    case "property" or "name": key ??= value; break;
                    case "content": content ??= value; break;
                }
            }
            if (key is not null && !string.IsNullOrWhiteSpace(content)) values.TryAdd(key, content);
        }

        string First(params string[] keys) => keys.Select(k => values.GetValueOrDefault(k)).FirstOrDefault(v => v is not null) ?? "";
        var title = First("og:title", "twitter:title");
        if (title.Length == 0) title = WebUtility.HtmlDecode(TitlePattern().Match(html).Groups[1].Value);
        return (Clean(First("og:site_name"), 60), Clean(title, 200), Clean(First("og:description", "twitter:description", "description"), 300),
            First("og:image:secure_url", "og:image", "og:image:url", "twitter:image", "twitter:image:src").Trim());
    }

    /// <summary>Entfernt Steuer- und Richtungszeichen, damit eine Seite den Chat nicht durcheinanderbringt.</summary>
    private static string Clean(string text, int length)
    {
        var clean = string.Join(' ', string.Concat(text.Select(c => char.IsControl(c) || c is >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069' ? ' ' : c))
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return clean.Length <= length ? clean : clean[..(length - 1)].TrimEnd() + "…";
    }

    private static string Decode(byte[] bytes, string? charset)
    {
        try { return Encoding.GetEncoding(charset?.Trim('"') ?? "utf-8").GetString(bytes); }
        // Manche Namen lehnt .NET mit einer anderen Ausnahme ab.
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { return Encoding.UTF8.GetString(bytes); }
    }

    public static bool IsYouTube(Uri link) => YouTubeId(link) is not null;

    internal static string? YouTubeId(Uri link)
    {
        var host = link.Host.ToLowerInvariant();
        var parts = link.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        string? id = null;
        if (host == "youtu.be") id = parts.FirstOrDefault();
        else if (host is "youtube.com" or "www.youtube.com" or "m.youtube.com" or "music.youtube.com")
            id = parts is ["shorts" or "embed" or "live", var direct, ..] ? direct
                : link.AbsolutePath == "/watch" ? link.Query.TrimStart('?').Split('&').FirstOrDefault(q => q.StartsWith("v="))?[2..] : null;
        return id is { Length: 11 } && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') ? id : null;
    }

    private static bool IsVideo(string type, Uri address) => type is "video/mp4" or "video/webm" or "video/quicktime" or "video/x-matroska" or "video/ogg" or "video/x-m4v"
        || (type is "application/octet-stream" or "" && Path.GetExtension(address.AbsolutePath).ToLowerInvariant() is ".mp4" or ".webm" or ".mov" or ".mkv" or ".m4v");

    private static string FileName(Uri address) => Clean(Uri.UnescapeDataString(address.Segments[^1].Trim('/')), 80);

    private static string FormatSize(long? bytes) => bytes is > 0 ? $"{bytes / 1024.0 / 1024:F1} MB" : "";

    internal static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        var b = address.GetAddressBytes();
        if (b.Length == 4)
            return b[0] is not (0 or 10 or 127 or >= 224) && !(b[0] == 100 && b[1] is >= 64 and <= 127) && !(b[0] == 169 && b[1] == 254)
                && !(b[0] == 172 && b[1] is >= 16 and <= 31) && !(b[0] == 192 && b[1] == 168) && !(b[0] == 192 && b[1] == 0 && b[2] is 0 or 2)
                && !(b[0] == 198 && b[1] is 18 or 19);
        // Nur global zugewiesene IPv6-Adressen, ohne die Übergangsnetze 6to4 und Teredo, die auf IPv4 zeigen.
        return (b[0] & 0xE0) == 0x20 && !(b[0] == 0x20 && b[1] == 0x02) && !(b[0] == 0x20 && b[1] == 0x01 && b[2] == 0 && b[3] == 0);
    }

    public void Dispose() => _http.Dispose();
}

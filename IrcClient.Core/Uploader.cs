using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace IrcClient.Core;

/// <param name="DeleteLink">Damit lässt sich das Hochgeladene wieder löschen, falls der Server das anbietet.</param>
public sealed record Uploaded(string Link, string? DeleteLink);

/// <summary>Womit ein Text angezeigt werden soll.</summary>
/// <param name="Syntax">Kennung bei dpaste.</param>
public sealed record TextFormat(string Name, string Extension, string Syntax)
{
    public static IReadOnlyList<TextFormat> All { get; } =
    [
        new("Text", ".txt", "text"), new("Markdown", ".md", "md"), new("C#", ".cs", "csharp"), new("Python", ".py", "python"),
        new("JavaScript", ".js", "js"), new("JSON", ".json", "json"), new("HTML", ".html", "html"), new("XML", ".xml", "xml"),
        new("Shell", ".sh", "bash"), new("C", ".c", "c"), new("C++", ".cpp", "cpp"), new("Java", ".java", "java"),
        new("SQL", ".sql", "sql"), new("Diff", ".diff", "diff"), new("Tcl", ".tcl", "tcl"),
    ];
}

/// <summary>Lädt Bilder und Texte auf den Server, den der Nutzer eingerichtet hat.</summary>
public sealed partial class Uploader : IDisposable
{
    public const int MaxText = 1_000_000;
    private const int MaxResponse = 1024 * 1024, MaxLink = 400;

    private readonly TimeSpan _silence;

    /// <param name="silence">So lange darf nichts vorangehen, bevor der Versuch endet.</param>
    public Uploader(TimeSpan? silence = null) => _silence = silence ?? TimeSpan.FromSeconds(45);

    // Weiterleitungen nicht folgen: Bild und Schlüssel gingen sonst an einen Server, den niemand ausgewählt hat.
    private readonly HttpClient _http = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.All, ConnectTimeout = TimeSpan.FromSeconds(15),
    }) { Timeout = System.Threading.Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize = MaxResponse };

    /// <exception cref="IOException">Das Hochladen hat nicht geklappt, die Meldung ist für den Nutzer gedacht.</exception>
    /// <exception cref="OperationCanceledException">Der Nutzer hat abgebrochen.</exception>
    public Task<Uploaded> UploadAsync(UploadServer server, CleanImage image, CancellationToken ct) =>
        SendAsync(server, new(RandomName("bild", image.Extension)), image.Data, image.MediaType, ct);

    /// <inheritdoc cref="UploadAsync(UploadServer, CleanImage, CancellationToken)"/>
    public Task<Uploaded> UploadTextAsync(UploadServer server, string text, TextFormat format, CancellationToken ct)
    {
        // Eingabefelder trennen Zeilen mit \r, das zeigen Server nicht als Zeilenumbruch.
        text = text.ReplaceLineEndings("\n");
        if (text.Length > MaxText) return Task.FromException<Uploaded>(new IOException(T("Der Text ist zu lang.")));
        var values = new UploadValues(RandomName("text", format.Extension), Input: text, Syntax: format.Syntax);
        return SendAsync(server, values, server.SendsInput ? null : Encoding.UTF8.GetBytes(text), "text/plain", ct);
    }

    // Der eigene Dateiname kann etwas verraten und landet bei manchen Servern im Link.
    private static string RandomName(string start, string extension) => $"{start}-{Random.Shared.Next():x8}{extension}";

    private async Task<Uploaded> SendAsync(UploadServer server, UploadValues values, byte[]? file, string mediaType, CancellationToken ct)
    {
        Watch? watch = null;
        try
        {
            using var request = Build(server, values, file, mediaType);
            using (watch = new Watch(request, _silence, ct))
            {
                using var response = await _http.SendAsync(request, watch.Token);
                return Read(server, request.RequestUri!, response, values, await response.Content.ReadAsStringAsync(watch.Token));
            }
        }
        // Die Verbindung wird dabei geschlossen, der nächste Versuch beginnt mit einer neuen.
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new IOException(watch is { IsSent: false }
                ? T("Das Hochladen an {0} kommt nicht voran. Prüfe die Verbindung und versuch es noch einmal.", server.Host)
                : T("{0} antwortet nicht. Prüfe die Verbindung und versuch es noch einmal.", server.Host));
        }
        catch (HttpRequestException ex) { throw new IOException(T("{0} ist nicht erreichbar oder antwortet fehlerhaft: {1}", server.Host, ex.Message), ex); }
        catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException or NotSupportedException) { throw new IOException(ex.Message, ex); }
    }

    /// <param name="data">Die Datei, null, wenn der Text in den Angaben steht.</param>
    private static HttpRequestMessage Build(UploadServer server, UploadValues values, byte[]? data, string mediaType)
    {
        var address = server.Address.Fill(values, Uri.EscapeDataString);
        var query = string.Join('&', server.Parameters.Select(p => $"{Uri.EscapeDataString(p.Name)}={Uri.EscapeDataString(p.Value.Fill(values))}"));
        if (query.Length > 0) address += (address.Contains('?') ? "&" : "?") + query;

        HttpContent? content = null;
        switch (server.Body)
        {
            case "MultipartFormData":
                var form = new MultipartFormDataContent();
                foreach (var (name, value) in server.Arguments) form.Add(new StringContent(value.Fill(values), Encoding.UTF8) { Headers = { ContentType = null } }, Quote(name));
                if (data is not null)
                {
                    var part = File(data, mediaType);
                    part.Headers.ContentDisposition = new("form-data") { Name = Quote(server.FormName), FileName = Quote(values.FileName) };
                    form.Add(part);
                }
                content = form;
                break;
            // Nicht FormUrlEncodedContent: das bricht bei langen Texten ab.
            case "FormURLEncoded":
                content = new StringContent(string.Join('&', server.Arguments.Select(a => $"{Encode(a.Name)}={Encode(a.Value.Fill(values))}")),
                    Encoding.UTF8, "application/x-www-form-urlencoded");
                break;
            case "JSON":
                var json = server.Data?.Fill(values, v => JsonEncodedText.Encode(v).ToString())
                    ?? JsonSerializer.Serialize(server.Arguments.ToDictionary(a => a.Name, a => a.Value.Fill(values)));
                content = new StringContent(json, Encoding.UTF8, "application/json");
                break;
            default:
                if (data is not null || values.Input.Length > 0) content = File(data ?? Encoding.UTF8.GetBytes(values.Input), mediaType);
                break;
        }

        var request = new HttpRequestMessage(server.Method, address) { Content = content };
        request.Headers.UserAgent.ParseAdd("ModernIrcClient");
        foreach (var (name, template) in server.Headers)
        {
            var value = template.Fill(values);
            if (name.Equals("User-Agent", StringComparison.OrdinalIgnoreCase)) request.Headers.UserAgent.Clear();
            if (request.Headers.TryAddWithoutValidation(name, value)) continue;
            if (content is null) throw new FormatException(T("Die Kopfzeile {0} in der Datei ist ungültig.", name));
            // Bei Formularen gehört die Trennmarke in den Content-Type, den darf die Datei nicht ersetzen.
            if (name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
            {
                if (server.Body == "MultipartFormData") continue;
                content.Headers.Remove(name);
            }
            if (!content.Headers.TryAddWithoutValidation(name, value)) throw new FormatException(T("Die Kopfzeile {0} in der Datei ist ungültig.", name));
        }
        return request;

        static ByteArrayContent File(byte[] data, string mediaType) => new(data) { Headers = { ContentType = new(mediaType) } };
        static string Encode(string value) => WebUtility.UrlEncode(value);
        // Manche Server verstehen Feldnamen ohne Anführungszeichen nicht.
        static string Quote(string name) => $"\"{name.Replace("\"", "%22").ReplaceLineEndings("")}\"";
    }

    private static Uploaded Read(UploadServer server, Uri address, HttpResponseMessage response, UploadValues sent, string body)
    {
        var next = response.Headers.Location is { } location ? new Uri(address, location) : null;
        var values = sent with { Response = body, ResponseUrl = (next ?? address).AbsoluteUri, Headers = [response.Headers, response.Content.Headers] };
        var isRedirect = (int)response.StatusCode is >= 300 and < 400;
        if (isRedirect && !server.Link.UsesRedirect) throw new IOException(T("{0} leitet weiter{1}. Trag diese Adresse in der Datei ein, wenn sie stimmt.", server.Host, (next is null ? "" : T(" zu {0}", next.GetLeftPart(UriPartial.Path)))));
        if (!isRedirect && !response.IsSuccessStatusCode) throw new IOException(T("{0} lehnt das Hochladen ab: {1}", server.Host, Reason(server, response, values)));

        string link;
        try { link = server.Link.Fill(values); }
        // Manche Server melden Fehler mit Status 200.
        catch (FormatException ex) { throw new IOException(Message(server, values) is { Length: > 0 } message ? T("{0} meldet: {1}", server.Host, message) : T("{0} hat keinen Link geliefert. {1}", server.Host, ex.Message), ex); }
        if (CheckLink(link) is not { } checkedLink) throw new IOException(T("{0} hat keinen brauchbaren Link geliefert{1}", server.Host, (Message(server, values) is { Length: > 0 } message ? ": " + message : ".")));

        string? delete = null;
        try { delete = server.DeleteLink is { } template ? CheckLink(template.Fill(values)) : null; }
        catch (FormatException) { } // Hochgeladen ist es trotzdem.
        return new(checkedLink, delete);
    }

    /// <summary>Der Link geht als Nachricht in den Chat, deshalb darf darin nichts anderes stehen.</summary>
    private static string? CheckLink(string text) => !text.Trim().Any(char.IsControl) && Uri.TryCreate(text.Trim(), UriKind.Absolute, out var link) && link.Scheme is "https" or "http"
        && link is { UserInfo: "", AbsoluteUri: { Length: <= MaxLink } address } ? address : null;

    private static string Reason(UploadServer server, HttpResponseMessage response, UploadValues values) => Message(server, values) is { Length: > 0 } message ? message : response.StatusCode switch
    {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => T("Der Schlüssel in der Datei wird nicht angenommen (Status {0}).", (int)response.StatusCode),
        HttpStatusCode.RequestEntityTooLarge => T("Es ist zu groß."),
        HttpStatusCode.UnsupportedMediaType => T("Dieses Format ist dort nicht erlaubt."),
        HttpStatusCode.TooManyRequests => T("Zu oft in kurzer Zeit. Versuch es später noch einmal."),
        HttpStatusCode.NotFound => T("Die Adresse zum Hochladen gibt es dort nicht (Status 404)."),
        var status => T("Status {0}.", (int)status),
    };

    private static string Message(UploadServer server, UploadValues values)
    {
        if (server.Error is null) return "";
        try
        {
            var text = string.Join(' ', string.Concat(server.Error.Fill(values).Select(c => char.IsControl(c) ? ' ' : c)).Split(' ', StringSplitOptions.RemoveEmptyEntries));
            return text.Length > 200 ? text[..200] + "…" : text;
        }
        catch (FormatException) { return ""; }
    }

    public void Dispose() => _http.Dispose();
}

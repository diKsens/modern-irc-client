using System.Net;
using System.Text.Json;

namespace IrcClient.Core;

/// <summary>Eine Datei, die auf einem Zipline-Server liegt.</summary>
public sealed record RemoteFile(string Id, string Name, DateTime? Created, long Size, string? Link);

public sealed record RemoteFiles(IReadOnlyList<RemoteFile> Files, bool HasMore);

// Liste und Löschen gibt es im Format von ShareX nicht. Zipline bietet beides mit demselben Schlüssel an.
public sealed partial class Uploader
{
    private const int FilesPerPage = 20;

    /// <summary>Ob der Server wie ein Zipline aussieht.</summary>
    public static bool CanList(UploadServer server) => ApiAddress(server) is not null;

    /// <summary>Gleich bei Einträgen, die dieselbe Liste liefern, etwa je einer für Bilder und für Texte.</summary>
    public static string? ListKey(UploadServer server) => ApiAddress(server) is { } api ? $"{api.Base}\n{api.Token}" : null;

    private static (Uri Base, string Token)? ApiAddress(UploadServer server)
    {
        var values = new UploadValues("");
        try
        {
            var upload = new Uri(server.Address.Fill(values, Uri.EscapeDataString));
            var token = server.Headers.FirstOrDefault(h => h.Name.Equals("Authorization", StringComparison.OrdinalIgnoreCase)).Value?.Fill(values);
            var path = upload.AbsolutePath.TrimEnd('/');
            if (string.IsNullOrEmpty(token) || !path.EndsWith("/api/upload", StringComparison.Ordinal)) return null;
            // Zipline kann auch unter einem Unterpfad liegen.
            return (new Uri(upload, path[..^"upload".Length]), token);
        }
        catch (Exception ex) when (ex is FormatException or UriFormatException) { return null; }
    }

    /// <param name="page">Ab 1, die neuesten zuerst.</param>
    /// <exception cref="IOException">Die Meldung ist für den Nutzer gedacht.</exception>
    public async Task<RemoteFiles> ListAsync(UploadServer server, int page, CancellationToken ct)
    {
        var body = await CallAsync(server, HttpMethod.Get, $"user/files?page={page}&perpage={FilesPerPage}&sortBy=createdAt&order=desc", ct);
        try
        {
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            var files = root.GetProperty("page").EnumerateArray().Select(f => new RemoteFile(
                f.GetProperty("id").GetString()!,
                Plain(Optional(f, "originalName") ?? Optional(f, "name") ?? "?"),
                DateTime.TryParse(Optional(f, "createdAt"), null, System.Globalization.DateTimeStyles.AdjustToUniversal, out var created) ? created.ToLocalTime() : null,
                f.TryGetProperty("size", out var size) && size.TryGetInt64(out var bytes) ? bytes : 0,
                Optional(f, "url") is { } url && Uri.TryCreate(ApiAddress(server)!.Value.Base, url, out var link) && link.Scheme is "https" or "http" ? link.AbsoluteUri : null)).ToList();
            var more = root.TryGetProperty("pages", out var pages) && pages.TryGetInt32(out var count) ? page < count : files.Count == FilesPerPage;
            return new(files, more);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or ArgumentNullException)
        {
            throw new IOException(T("{0} antwortet anders als ein Zipline-Server.", server.Host), ex);
        }

        static string? Optional(JsonElement element, string name) => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        static string Plain(string name) => string.Concat(name.Select(c => char.IsControl(c) || c is >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069' ? ' ' : c));
    }

    /// <summary>Löscht endgültig.</summary>
    /// <exception cref="IOException">Die Meldung ist für den Nutzer gedacht.</exception>
    public async Task DeleteAsync(UploadServer server, RemoteFile file, CancellationToken ct)
    {
        // Die Kennung stammt vom Server und darf nicht auf andere Adressen der API zeigen.
        if (file.Id.Length == 0 || !file.Id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) throw new IOException(T("Die Kennung der Datei ist ungültig."));
        await CallAsync(server, HttpMethod.Delete, $"user/files/{file.Id}", ct);
    }

    private async Task<string> CallAsync(UploadServer server, HttpMethod method, string path, CancellationToken ct)
    {
        if (ApiAddress(server) is not { } api) throw new IOException(T("Für {0} gibt es keine Liste.", server.Host));
        try
        {
            using var request = new HttpRequestMessage(method, new Uri(api.Base, path));
            request.Headers.UserAgent.ParseAdd("ModernIrcClient");
            request.Headers.TryAddWithoutValidation("Authorization", api.Token);
            using var watch = new Watch(request, _silence, ct);
            using var response = await _http.SendAsync(request, watch.Token);
            if (response.IsSuccessStatusCode) return await response.Content.ReadAsStringAsync(watch.Token);
            throw new IOException(response.StatusCode switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => T("{0} nimmt den Schlüssel dafür nicht an.", server.Host),
                HttpStatusCode.NotFound => method == HttpMethod.Delete ? T("Die Datei gibt es nicht mehr.") : T("{0} bietet keine Liste an.", server.Host),
                var status => T("{0} antwortet mit Status {1}.", server.Host, (int)status),
            });
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new IOException(T("{0} antwortet nicht.", server.Host)); }
        catch (HttpRequestException ex) { throw new IOException(T("{0} ist nicht erreichbar: {1}", server.Host, ex.Message), ex); }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException) { throw new IOException(ex.Message, ex); }
    }
}

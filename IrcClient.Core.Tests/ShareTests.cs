using System.Net;
using System.Text;

namespace IrcClient.Core.Tests;

public sealed class ShareTests : IDisposable
{
    private const string Secret = "GPS-Geheim";

    // 1x1 Pixel, mit Angaben, die nicht ins Netz sollen.
    private static byte[] Png => [.. Convert.FromHexString("89504E470D0A1A0A"), .. Chunk("IHDR", Convert.FromHexString("00000001000000010802000000")), .. Chunk("tEXt", Encoding.ASCII.GetBytes(Secret)),
        .. Chunk("eXIf", Encoding.ASCII.GetBytes(Secret)), .. Chunk("IDAT", [1, 2, 3]), .. Chunk("IEND", []), .. Encoding.ASCII.GetBytes(Secret)];

    private readonly HttpListener _listener = new();
    private readonly string _base;
    private readonly string _folder = Directory.CreateTempSubdirectory().FullName;
    private readonly Uploader _uploader = new();
    private string _method = "", _query = "", _body = "", _contentType = "";
    private WebHeaderCollection _headers = [];
    private int _requests;

    public ShareTests()
    {
        using (var free = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0))
        {
            free.Start();
            _base = $"http://127.0.0.1:{((IPEndPoint)free.LocalEndpoint).Port}/";
        }
        _listener.Prefixes.Add(_base);
        _listener.Start();
        _ = ServeAsync();
    }

    public void Dispose()
    {
        _listener.Close();
        _uploader.Dispose();
        Directory.Delete(_folder, true);
    }

    private static byte[] Chunk(string name, byte[] data) => [0, 0, 0, (byte)data.Length, .. Encoding.ASCII.GetBytes(name), .. data, 9, 9, 9, 9];

    private static byte[] Large(int size) => [.. Convert.FromHexString("89504E470D0A1A0A"), .. Chunk("IHDR", Convert.FromHexString("00000001000000010802000000")),
        (byte)(size >> 24), (byte)(size >> 16), (byte)(size >> 8), (byte)size, .. "IDAT"u8, .. new byte[size], 9, 9, 9, 9, .. Chunk("IEND", [])];

    private async Task ServeAsync()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext context;
            try { context = await _listener.GetContextAsync(); }
            catch (Exception) { return; }
            var request = context.Request;
            using (var body = new MemoryStream())
            {
                await request.InputStream.CopyToAsync(body);
                _body = Encoding.Latin1.GetString(body.ToArray());
            }
            (_method, _query, _contentType, _headers) = (request.HttpMethod, request.Url!.Query, request.ContentType ?? "", (WebHeaderCollection)request.Headers);
            _requests++;
            var (status, answer) = request.Url.AbsolutePath switch
            {
                "/json" => (200, """{"files":[{"name":"a b.png","url":"https://i.example/a.png"}],"delete":"https://i.example/weg?k=1"}"""),
                "/text" => (200, "https://i.example/b.png\n"),
                "/zeilen" => (200, "https://i.example/b.png\r\nQUIT :weg"),
                "/script" => (200, "javascript:alert(1)"),
                "/xml" => (200, "<r><link href='https://i.example/x.png'/></r>"),
                "/html" => (200, "<a href=\"https://i.example/r.png\">Bild</a>"),
                "/fehler" => (200, """{"error":{"message":"Speicher\nvoll"}}"""),
                "/verboten" => (403, "nein"),
                "/z/api/user/files" => (200, """{"page":[{"id":"cl1","name":"x.png","originalName":"Fo\u202eto.png","size":12,"createdAt":"2026-12-01T10:00:00.000Z","url":"/u/x.png"}],"total":21,"pages":2}"""),
                "/z/api/user/files/cl1" => (200, "{}"),
                "/weiter" => (302, ""),
                _ => (404, ""),
            };
            context.Response.StatusCode = status;
            if (status == 302) context.Response.RedirectLocation = "/fertig.png";
            context.Response.Close(Encoding.UTF8.GetBytes(answer), false);
        }
    }

    private Task<Uploaded> Upload(string path, string more = "") =>
        _uploader.UploadAsync(UploadServer.Parse($$"""{"Version":"17.0.0","RequestURL":"{{_base}}{{path}}"{{(more.Length > 0 ? "," + more : "")}}}"""), CleanImage.From(Png), default);

    [Fact]
    public async Task Sends_a_form_like_ShareX_and_reads_the_link()
    {
        var image = await Upload("json", """
            "Name":"Mein Server","DestinationType":"ImageUploader, FileUploader","RequestMethod":"POST","Parameters":{"ordner":"a&b"},
            "Headers":{"Authorization":"token-ohne-schema","X-Key":"{base64:nutzer:pw}"},"Body":"MultipartFormData","Arguments":{"art":"bild"},
            "FileFormName":"datei","URL":"{json:files[0].url}","DeletionURL":"{json:delete}"
            """);
        Assert.Equal(new("https://i.example/a.png", "https://i.example/weg?k=1"), image);
        Assert.Equal(("POST", "?ordner=a%26b"), (_method, _query));
        Assert.Equal("token-ohne-schema", _headers["Authorization"]);
        Assert.Equal(Convert.ToBase64String("nutzer:pw"u8), _headers["X-Key"]);
        Assert.Contains("name=\"art\"\r\n\r\nbild\r\n", _body);
        Assert.Matches("name=\"datei\"; filename=\"bild-[0-9a-f]{8}\\.png\"", _body);
        Assert.Contains("Content-Type: image/png", _body);
        Assert.DoesNotContain(Secret, _body);
    }

    [Fact]
    public async Task Sends_the_plain_file()
    {
        Assert.Equal("https://i.example/b.png", (await Upload("text", """ "RequestMethod":"PUT","Body":"Binary","Parameters":{"n":"{filename}"},"Headers":{"Content-Type":"image/x-test"} """)).Link);
        Assert.Equal(("PUT", "image/x-test"), (_method, _contentType));
        Assert.Matches("^\\?n=bild-[0-9a-f]{8}\\.png$", _query);
        Assert.Equal(CleanImage.From(Png).Data, Encoding.Latin1.GetBytes(_body));
    }

    [Theory]
    [InlineData("json", "https://i.example/{json:$.files[0]['name']}", "https://i.example/a%20b.png")]
    [InlineData("xml", "{xml:/r/link/@href}", "https://i.example/x.png")]
    [InlineData("html", "{regex:href=\\\"(.+?)\\\"|1}", "https://i.example/r.png")]
    [InlineData("html", "{regex:{response}|https:[^\\\"]+|0}", "https://i.example/r.png")]
    public async Task Understands_answers(string path, string template, string link) => Assert.Equal(link, (await Upload(path, $"\"URL\":\"{template}\"")).Link);

    // Der eine Server liest alles und schweigt, der andere nimmt gar nichts an.
    [Theory]
    [InlineData(true, 1_000, "antwortet nicht")]
    [InlineData(false, 32 << 20, "kommt nicht voran")]
    public async Task Gives_up_when_nothing_moves(bool reads, int size, string expected)
    {
        using var silent = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        var accepted = Task.Run(async () =>
        {
            var client = await silent.AcceptTcpClientAsync();
            if (reads) _ = client.GetStream().CopyToAsync(Stream.Null);
            return client;
        });
        using var uploader = new Uploader(TimeSpan.FromSeconds(1));
        var server = UploadServer.Parse($$"""{"Version":"17.0.0","RequestURL":"http://127.0.0.1:{{((IPEndPoint)silent.LocalEndpoint).Port}}/"}""");

        var error = await Assert.ThrowsAsync<IOException>(() => uploader.UploadAsync(server, CleanImage.From(Large(size)), default));

        Assert.Contains(expected, error.Message);
        (await accepted).Dispose();
    }

    [Fact]
    public async Task Never_follows_redirects()
    {
        Assert.Contains("leitet weiter", (await Assert.ThrowsAsync<IOException>(() => Upload("weiter"))).Message);
        Assert.Equal(1, _requests);
        Assert.Equal(_base + "fertig.png", (await Upload("weiter", """ "URL":"{responseurl}" """)).Link);
        Assert.Equal(2, _requests);
    }

    [Theory]
    [InlineData("zeilen", "", "keinen brauchbaren Link")]
    [InlineData("script", "", "keinen brauchbaren Link")]
    [InlineData("verboten", "", "Schlüssel")]
    [InlineData("gibtsnicht", "", "404")]
    [InlineData("text", "{json:url}", "kein JSON")]
    [InlineData("fehler", "{json:url}", "Speicher voll")]
    public async Task Explains_failures(string path, string template, string expected)
    {
        var more = """ "ErrorMessage":"{json:error.message}" """ + (template.Length > 0 ? $",\"URL\":\"{template}\"" : "");
        Assert.Contains(expected, (await Assert.ThrowsAsync<IOException>(() => Upload(path, more))).Message);
    }

    [Theory]
    [InlineData("$json:files[0].url$", "json", "https://i.example/a.png")]
    [InlineData("https://i.example/{x}/$json:files[0].name$", "json", "https://i.example/%7Bx%7D/a%20b.png")]
    [InlineData("$regex:1,1$", "html", "https://i.example/r.png")]
    [InlineData("$regex:1|1$", "html", "https://i.example/r.png")]
    [InlineData("$response$", "text", "https://i.example/b.png")]
    public async Task Reads_files_from_old_versions(string template, string path, string link)
    {
        var server = UploadServer.Parse($$"""{"RequestURL":"{{_base}}{{path}}","FileFormName":"f","RegexList":["href=\"(\\w+.{2}[^\"]+)\""],"URL":"{{template}}"}""");
        Assert.Equal(link, (await _uploader.UploadAsync(server, CleanImage.From(Png), default)).Link);
    }

    [Theory]
    [InlineData("kein json", "keine gültige")]
    [InlineData("{}", "RequestURL")]
    [InlineData("""{"RequestURL":"ftp://a.example"}""", "Adresse")]
    [InlineData("""{"RequestURL":"https://a.example","DestinationType":"URLShortener"}""", "weder Bilder noch Texte")]
    [InlineData("""{"RequestURL":"https://a.example","Body":"XML"}""", "XML")]
    [InlineData("""{"RequestURL":"https://a.example","RequestMethod":"GET"}""", "GET")]
    [InlineData("""{"RequestURL":"https://a.example","Arguments":{"a":"{inputbox:Name}"}}""", "fragt")]
    [InlineData("""{"Version":"17.0.0","RequestURL":"https://a.example","URL":"{neues}"}""", "kennt")]
    [InlineData("""{"Version":"17.0.0","RequestURL":"https://a.example","URL":"{json:a"}""", "geschlossen")]
    [InlineData("""{"RequestURL":"https://a.example","Headers":{"a":"{response}"}}""", "bevor")]
    public void Rejects_unusable_files(string text, string expected) => Assert.Contains(expected, Assert.Throws<FormatException>(() => UploadServer.Parse(text)).Message);

    [Fact]
    public void Shows_where_images_go()
    {
        var server = UploadServer.Parse("""{"Name":"Ei\u202Ens","RequestURL":"bilder.example:8443/api"}""");
        Assert.Equal(("Eins", "bilder.example:8443", true), (server.Name, server.Host, server.IsEncrypted));
        Assert.False(UploadServer.Parse("""{"RequestURL":"http://nas.local/api"}""").IsEncrypted);
    }

    [Theory]
    [InlineData("TEILEN.md")]
    [InlineData("en/SHARING.md")]
    public void Examples_in_the_documentation_work(string doc)
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder!.FullName, "IrcClient.sln"))) folder = folder.Parent;
        var examples = File.ReadAllText(Path.Combine(folder.FullName, "docs", doc)).Split("```json")[1..];
        Assert.Equal(["Catbox", "ImgBB", "Zipline"], examples.Select(e => UploadServer.Parse(e[..e.IndexOf("```")]).Name));
        var dpaste = UploadServer.Parse(UploadServers.Dpaste);
        Assert.Equal((false, true, "dpaste.com"), (dpaste.TakesImages, dpaste.TakesText, dpaste.Host));
    }

    // ---- Texte ----

    private static TextFormat Python => TextFormat.All.Single(f => f.Name == "Python");

    private UploadServer Server(string rest) => UploadServer.Parse($$"""{"Version":"17.0.0","RequestURL":"{{_base}}text",{{rest}}}""");

    [Fact]
    public async Task Sends_text_as_a_form_field()
    {
        var server = Server(""" "DestinationType":"TextUploader","Body":"FormURLEncoded","Arguments":{"content":"{input}","syntax":"{syntax}"} """);
        Assert.Equal((false, true), (server.TakesImages, server.TakesText));
        var text = "a&b=c {json:x}\rzweite Zeile ä" + new string('x', 200_000);
        Assert.Equal("https://i.example/b.png", (await _uploader.UploadTextAsync(server, text, Python, default)).Link);
        Assert.StartsWith("content=a%26b%3Dc+%7Bjson%3Ax%7D%0Azweite+Zeile+%C3%A4xxx", _body);
        Assert.EndsWith("&syntax=python", _body);
        Assert.StartsWith("application/x-www-form-urlencoded", _contentType);
    }

    [Theory]
    [InlineData(""" "DestinationType":"TextUploader","Body":"JSON","Data":"{\"t\":\"{input}\"}" """)]
    [InlineData(""" "DestinationType":"TextUploader","Body":"JSON","Arguments":{"t":"{input}"} """)]
    public async Task Sends_text_as_json(string rest)
    {
        await _uploader.UploadTextAsync(Server(rest), "Er sagt \"hallo\"\r\n\\o/", Python, default);
        using var json = System.Text.Json.JsonDocument.Parse(_body);
        Assert.Equal("Er sagt \"hallo\"\n\\o/", json.RootElement.GetProperty("t").GetString());
    }

    [Fact]
    public async Task Sends_text_as_a_file_to_file_servers()
    {
        var server = Server(""" "DestinationType":"ImageUploader, FileUploader","Body":"MultipartFormData","FileFormName":"file" """);
        Assert.Equal((true, true), (server.TakesImages, server.TakesText));
        await _uploader.UploadTextAsync(server, "print(1)\rprint(2)", Python, default);
        Assert.Matches("name=\"file\"; filename=\"text-[0-9a-f]{8}\\.py\"", _body);
        Assert.Contains("print(1)\nprint(2)", _body);
        Assert.False(Server(""" "DestinationType":"ImageUploader" """).TakesText);
        await Assert.ThrowsAsync<IOException>(() => _uploader.UploadTextAsync(server, new string('x', Uploader.MaxText + 1), Python, default));
    }

    // ---- Zipline ----

    [Fact]
    public async Task Lists_and_deletes_files_on_zipline()
    {
        var server = UploadServer.Parse($$"""{"Version":"17.0.0","RequestURL":"{{_base}}z/api/upload","Headers":{"authorization":"tok"} }""");
        Assert.True(Uploader.CanList(server));
        var result = await _uploader.ListAsync(server, 1, default);
        Assert.Equal(("?page=1&perpage=20&sortBy=createdAt&order=desc", "tok"), (_query, _headers["Authorization"]));
        var file = Assert.Single(result.Files);
        Assert.Equal(("cl1", "Fo to.png", 12L, _base + "u/x.png"), (file.Id, file.Name, file.Size, file.Link));
        Assert.True(result.HasMore);
        await _uploader.DeleteAsync(server, file, default);
        Assert.Equal("DELETE", _method);
        await Assert.ThrowsAsync<IOException>(() => _uploader.DeleteAsync(server, file with { Id = "../users" }, default));
        await Assert.ThrowsAsync<IOException>(() => _uploader.DeleteAsync(server, file with { Id = "weg" }, default));
        Assert.False(Uploader.CanList(UploadServer.Parse($$"""{"RequestURL":"{{_base}}z/api/upload"}""")));
        Assert.False(Uploader.CanList(UploadServer.Parse(UploadServers.Dpaste)));
    }

    // ---- Metadaten ----

    [Fact]
    public void Removes_metadata_from_png()
    {
        var clean = CleanImage.From(Png);
        Assert.DoesNotContain(Secret, Encoding.Latin1.GetString(clean.Data));
        Assert.Equal([.. Convert.FromHexString("89504E470D0A1A0A"), .. Chunk("IHDR", Convert.FromHexString("00000001000000010802000000")), .. Chunk("IDAT", [1, 2, 3]), .. Chunk("IEND", [])], clean.Data);
    }

    private static byte[] Segment(byte marker, params byte[] body) => [0xFF, marker, 0, (byte)(body.Length + 2), .. body];

    [Fact]
    public void Removes_metadata_from_jpeg_but_keeps_the_rotation()
    {
        byte[] secret = [.. Encoding.ASCII.GetBytes(Secret)];
        byte[] exif = [.. "Exif\0\0"u8, .. "II"u8, 42, 0, 8, 0, 0, 0, 1, 0, 0x12, 0x01, 3, 0, 1, 0, 0, 0, 6, 0, 0, 0, 0, 0, 0, 0, .. secret];
        byte[] profile = Segment(0xE2, [.. "ICC_PROFILE\0"u8, 1, 1, 7]), table = Segment(0xDB, 1, 2, 3), scan = [.. Segment(0xDA, 1, 2), 5, 0xFF, 0, 6, 0xFF, 0xD0, 7];
        byte[] image = [0xFF, 0xD8, .. Segment(0xE0, [.. "JFIF\0"u8, 1, 1, 0, 0, 1, 0, 1, 0, 0]), .. Segment(0xE1, exif), .. Segment(0xE1, secret), .. Segment(0xED, secret), .. profile,
            .. Segment(0xFE, secret), .. table, .. scan, .. table, .. scan, 0xFF, 0xD9, .. secret];

        var clean = CleanImage.From(image).Data;
        Assert.DoesNotContain(Secret, Encoding.Latin1.GetString(clean));
        byte[] rotation = Segment(0xE1, [.. "Exif\0\0"u8, .. "MM"u8, 0, 42, 0, 0, 0, 8, 0, 1, 1, 0x12, 0, 3, 0, 0, 0, 1, 0, 6, 0, 0, 0, 0, 0, 0]);
        Assert.Equal([0xFF, 0xD8, .. Segment(0xE0, [.. "JFIF\0"u8, 1, 1, 0, 0, 1, 0, 1, 0, 0]), .. profile, .. rotation, .. table, .. scan, .. table, .. scan, 0xFF, 0xD9], clean);
        Assert.Equal(clean, CleanImage.From(clean).Data);
    }

    [Fact]
    public void Removes_metadata_from_gif_and_webp()
    {
        byte[] secret = [.. Encoding.ASCII.GetBytes(Secret)], start = [.. "GIF89a"u8, 1, 0, 1, 0, 0x80, 0, 0, 1, 2, 3, 4, 5, 6];
        byte[] loop = [0x21, 0xFF, 11, .. "NETSCAPE2.0"u8, 3, 1, 0, 0, 0], picture = [0x2C, 0, 0, 0, 0, 1, 0, 1, 0, 0, 2, 2, 0x44, 1, 0];
        byte[] gif = [.. start, .. loop, 0x21, 0xFE, (byte)secret.Length, .. secret, 0, 0x21, 0xFF, 11, .. "XMP DataXMP"u8, (byte)secret.Length, .. secret, 0, .. picture, 0x3B, .. secret];
        Assert.Equal([.. start, .. loop, .. picture, 0x3B], CleanImage.From(gif).Data);

        byte[] Part(string name, params byte[] data) => [.. Encoding.ASCII.GetBytes(name), (byte)data.Length, 0, 0, 0, .. data, .. new byte[data.Length & 1]];
        byte[] Webp(params byte[] parts) => [.. "RIFF"u8, (byte)(parts.Length + 4), 0, 0, 0, .. "WEBP"u8, .. parts];
        byte[] source = Webp([.. Part("VP8X", 0x1C, 0, 0, 0, 0, 0, 0, 0, 0, 0), .. Part("VP8 ", 1, 2, 3), .. Part("EXIF", secret), .. Part("XMP ", secret)]);
        Assert.Equal(Webp([.. Part("VP8X", 0x10, 0, 0, 0, 0, 0, 0, 0, 0, 0), .. Part("VP8 ", 1, 2, 3)]), CleanImage.From(source).Data);
    }

    [Fact]
    public void Rejects_broken_and_unknown_images()
    {
        foreach (var image in new[] { Png[..40], [0xFF, 0xD8, 0xFF, 0xE1, 0xFF], [.. "GIF89a"u8, 1], [.. "RIFF"u8, 9, 0, 0, 0, .. "WEBP"u8, 1], [], Encoding.ASCII.GetBytes("<svg/>") })
            Assert.Throws<InvalidDataException>(() => CleanImage.From(image));
    }

    // ---- Eingerichtete Server ----

    [Fact]
    public void Keeps_servers_and_history()
    {
        var servers = new UploadServers(Path.Combine(_folder, "bilderserver"));
        Assert.Null(servers.Find("", forText: false));
        var file = Path.Combine(_folder, "x.sxcu");
        File.WriteAllText(file, """{"Name":"../Mein Server","RequestURL":"https://a.example"}""");
        var id = servers.Add(file);
        Assert.Equal("Mein-Server-server", id);
        File.WriteAllText(Path.Combine(_folder, "bilderserver", "kaputt.sxcu"), "{");
        Assert.Equal(id, servers.Find("gelöscht", forText: false)?.Id);
        var dpaste = servers.AddDpaste();
        // Wer für Bilder nichts Passendes gewählt hat, bekommt einen Server, der Bilder nimmt.
        Assert.Equal(id, servers.Find(dpaste, forText: false)?.Id);
        Assert.Equal(id, servers.Find(id, forText: true)?.Id);
        Assert.Equal(dpaste, servers.Find(dpaste, forText: true)?.Id);
        servers.Remove(dpaste);
        servers.Remove(id);
        Assert.Empty(servers.Load());

        var first = new SharedUpload(new(2026, 1, 1), "A", "https://a.example/1", null);
        servers.Remember(first);
        servers.Remember(first with { Link = "https://a.example/2" });
        Assert.Equal("https://a.example/2", servers.History()[0].Link);
        servers.Forget(first);
        Assert.Single(servers.History());
    }
}

using System.Buffers.Binary;
using System.Net;
using System.Text;

namespace IrcClient.Core.Tests;

public sealed class LinkPreviewTests : IDisposable
{
    private readonly HttpListener _server = new();
    private readonly string _base;

    public LinkPreviewTests()
    {
        using (var free = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0))
        {
            free.Start();
            _base = $"http://127.0.0.1:{((IPEndPoint)free.LocalEndpoint).Port}/";
        }
        _server.Prefixes.Add(_base);
        _server.Start();
        _ = ServeAsync();
    }

    public void Dispose() => _server.Close();

    [Theory]
    [InlineData("zeichensatz", "Titel", "")]
    [InlineData("zeichensatz.txt", "zeichensatz.txt", "Hallo")]
    public async Task Refused_charset_falls_back_to_utf8(string path, string title, string text)
    {
        using var loader = new LinkPreviewLoader(allowPrivate: true);
        var preview = (await loader.LoadAsync(new(_base + path))).Preview!;
        Assert.Equal((title, text), (preview.Title, preview.Text.Trim()));
    }

    private static byte[] Film { get; } = [0, 0, 0, 24, .. "ftypmp42"u8, .. Enumerable.Range(0, 100_000).Select(i => (byte)i)];

    private static byte[] Png(int width, int height)
    {
        var data = new byte[64];
        "\u0089PNG\r\n\u001a\n".Select(c => (byte)c).ToArray().CopyTo(data, 0);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(16), width);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(20), height);
        return data;
    }

    private async Task ServeAsync()
    {
        while (_server.IsListening)
        {
            HttpListenerContext context;
            try { context = await _server.GetContextAsync(); }
            catch (Exception) { return; }
            var (type, body) = context.Request.Url!.AbsolutePath switch
            {
                "/bild.png" => ("image/png", Png(640, 480)),
                "/riesig.png" => ("image/png", Png(60000, 60000)),
                "/falsch.png" => ("image/png", Encoding.UTF8.GetBytes(new string('x', 100))),
                "/gross.png" => ("image/png", new byte[11 * 1024 * 1024]),
                "/film.mp4" => ("video/mp4", Film),
                "/liste.mp4" => ("video/mp4", Encoding.UTF8.GetBytes("#EXTM3U\nhttp://192.168.1.1/neustart\n")),
                "/seite" => ("text/html", Encoding.UTF8.GetBytes("""<html><title>Alt</title><meta property="og:title" content="Titel &amp; mehr"><meta content='Text' name=description><meta property="og:image" content="/bild.png">""")),
                "/zeichensatz" => ("text/html; charset=utf-7", Encoding.UTF8.GetBytes("<title>Titel</title>                    ")),
                "/zeichensatz.txt" => ("text/plain; charset=utf-7", Encoding.UTF8.GetBytes("Hallo                              ")),
                "/code.py" => ("application/octet-stream", Encoding.UTF8.GetBytes("print(1)\n")),
                "/u/notiz.md" => ("text/html", Encoding.UTF8.GetBytes("<title>Ansicht</title>")),
                "/raw/notiz.md" => ("text/plain; charset=utf-8", Encoding.UTF8.GetBytes("# Grüße")),
                "/lang.txt" => ("text/plain", Encoding.UTF8.GetBytes(new string('a', TextPreview.MaxBytes + 5000))),
                "/u/fehlt.txt" => ("text/plain", Encoding.UTF8.GetBytes("direkt")),
                _ => ("", []),
            };
            try
            {
                if (context.Request.Url.AbsolutePath == "/weiter") context.Response.Redirect("/film.mp4");
                else if (context.Request.Url.AbsolutePath == "/schleife") context.Response.Redirect("/schleife");
                else if (type.Length == 0) context.Response.StatusCode = 404;
                else
                {
                    context.Response.ContentType = type;
                    if (context.Request.Headers["Range"] is { } range && int.Parse(range["bytes=".Length..].Split('-')[0]) is var from)
                    {
                        context.Response.StatusCode = 206;
                        context.Response.Headers["Content-Range"] = $"bytes {from}-{body.Length - 1}/{body.Length}";
                        body = body[from..];
                    }
                    await context.Response.OutputStream.WriteAsync(body);
                }
                context.Response.Close();
            }
            catch (Exception) { } // Client hat vorzeitig aufgelegt.
        }
    }

    private async Task<Preview?> Load(string path)
    {
        using var loader = new LinkPreviewLoader(allowPrivate: true);
        return (await loader.LoadAsync(new Uri(_base + path))).Preview;
    }

    [Fact]
    public async Task Loads_texts_and_limits_their_size()
    {
        var code = (await Load("code.py"))!;
        Assert.Equal((PreviewKind.Text, "print(1)", "py", false), (code.Kind, code.Text, code.Description, code.Truncated));
        var note = (await Load("u/notiz.md"))!;
        Assert.Equal(("# Grüße", "md", "notiz.md"), (note.Text, note.Description, note.Title));
        Assert.Equal("direkt", (await Load("u/fehlt.txt"))!.Text);
        var large = (await Load("lang.txt"))!;
        Assert.Equal((TextPreview.MaxBytes, true), (large.Text.Length, large.Truncated));
    }

    [Fact]
    public async Task Image_page_and_video_are_recognised()
    {
        Assert.True(await Load("bild.png") is { Kind: PreviewKind.Image, Width: 640, Height: 480, Image.Length: 64 });
        Assert.True(await Load("seite") is { Kind: PreviewKind.Page, Title: "Titel & mehr", Description: "Text", Width: 640 });
        Assert.True(await Load("weiter") is { Kind: PreviewKind.Video, Title: "film.mp4", Media.AbsolutePath: "/film.mp4" });
    }

    [Theory]
    [InlineData("riesig.png")]
    [InlineData("falsch.png")]
    [InlineData("gross.png")]
    [InlineData("schleife")]
    [InlineData("fehlt")]
    public async Task Bad_answers_show_nothing(string path) => Assert.Null(await Load(path));

    [Fact]
    public async Task Private_and_unknown_hosts_are_not_contacted()
    {
        using var loader = new LinkPreviewLoader();
        Assert.Equal(default, await loader.LoadAsync(new Uri(_base + "bild.png")));
        using var trusted = new LinkPreviewLoader(allowPrivate: true);
        Assert.Equal(new(null, NotListed: true), await trusted.LoadAsync(new Uri(_base + "bild.png"), PreviewWhitelist.Default));
    }

    [Fact]
    public async Task Videos_play_through_a_checked_relay()
    {
        using var http = new HttpClient();
        using var open = new LinkPreviewLoader(allowPrivate: true);
        using (var relay = open.Relay(new(_base + "weiter")))
        {
            Assert.Equal(Film, await http.GetByteArrayAsync(relay.Address));
            var request = new HttpRequestMessage(HttpMethod.Get, relay.Address) { Headers = { Range = new(50_000, null) } };
            using var part = await http.SendAsync(request); // So springt die Videobibliothek.
            Assert.Equal((HttpStatusCode.PartialContent, 50_000L), (part.StatusCode, part.Content.Headers.ContentRange?.From));
            Assert.Equal(Film[50_000..], await part.Content.ReadAsByteArrayAsync());
            Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync(new Uri(relay.Address, "/raten"))).StatusCode);
        }
        using (var list = open.Relay(new(_base + "liste.mp4"))) Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await http.GetAsync(list.Address)).StatusCode);

        using var guarded = new LinkPreviewLoader(); // Der Testserver steht aus seiner Sicht im eigenen Netz.
        using (var relay = guarded.Relay(new(_base + "film.mp4"))) Assert.Equal(HttpStatusCode.BadGateway, (await http.GetAsync(relay.Address)).StatusCode);
    }

    [Fact]
    public async Task Https_over_an_encrypted_tunnel_is_still_encrypted_to_the_site()
    {
        using var key = System.Security.Cryptography.RSA.Create(2048);
        using var own = new System.Security.Cryptography.X509Certificates.CertificateRequest("CN=localhost", key,
                System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        // Windows kann mit dem flüchtigen Schlüssel kein TLS anbieten.
        using var certificate = System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadPkcs12(
            own.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pkcs12), null);
        using var bouncer = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        bouncer.Start();
        var first = new TaskCompletionSource<int>();
        var server = Task.Run(async () =>
        {
            using var peer = await bouncer.AcceptTcpClientAsync();
            await using var tls = new System.Net.Security.SslStream(peer.GetStream());
            await tls.AuthenticateAsServerAsync(certificate);
            var one = new byte[1];
            await tls.ReadExactlyAsync(one);
            first.SetResult(one[0]);
        });
        using var loader = new LinkPreviewLoader(route: () => async (_, _, ct) =>
        {
            var tcp = new System.Net.Sockets.TcpClient();
            await tcp.ConnectAsync((IPEndPoint)bouncer.LocalEndpoint, ct);
            var tls = new System.Net.Security.SslStream(tcp.GetStream(), false, (_, _, _, _) => true);
            await tls.AuthenticateAsClientAsync("localhost");
            return tls;
        });
        var load = loader.LoadAsync(new Uri("https://example.org/seite"));
        Assert.Equal(0x16, await first.Task.WaitAsync(TimeSpan.FromSeconds(10))); // TLS-Handshake, keine Anfrage im Klartext.
        await server;
        await load;
    }

    [Theory]
    [InlineData("8.8.8.8", true)]
    [InlineData("10.1.2.3", false)]
    [InlineData("172.20.0.1", false)]
    [InlineData("192.168.178.1", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("::1", false)]
    [InlineData("::ffff:192.168.0.1", false)]
    [InlineData("fd00::1", false)]
    [InlineData("64:ff9b::a00:1", false)]
    [InlineData("2002:c0a8:0101::1", false)]
    [InlineData("2a00:1450:4001::1", true)]
    public void Private_networks_are_blocked(string address, bool expected) => Assert.Equal(expected, LinkPreviewLoader.IsPublic(IPAddress.Parse(address)));

    [Theory]
    [InlineData("https://www.youtube.com/watch?t=3&v=dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://youtu.be/dQw4w9WgXcQ?t=1", "dQw4w9WgXcQ")]
    [InlineData("https://youtube.com/shorts/dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://youtube.com/@kanal", null)]
    [InlineData("https://youtube.com.example.org/watch?v=dQw4w9WgXcQ", null)]
    public void YouTube_links(string link, string? id) => Assert.Equal(id, LinkPreviewLoader.YouTubeId(new Uri(link)));

    [Theory]
    [InlineData("https://i.imgur.com/a.png", true)]
    [InlineData("http://i.imgur.com/a.png", false)]
    [InlineData("https://imgur.com.evil.example/a.png", false)]
    [InlineData("https://evilimgur.com/a.png", false)]
    public void Trusted_hosts(string link, bool expected) => Assert.Equal(expected, PreviewWhitelist.Default.MayLoad(new Uri(link)));

    [Theory]
    [InlineData("https://a.example/x.JPG", true, false, false, true)]
    [InlineData("https://a.example/x.jpg", false, true, true, false)]
    [InlineData("https://a.example/x.mp4", true, false, true, false)]
    [InlineData("https://youtu.be/dQw4w9WgXcQ", false, false, true, false)]
    [InlineData("https://youtu.be/dQw4w9WgXcQ", false, true, false, true)]
    [InlineData("https://a.example/seite", false, false, true, true)]
    [InlineData("https://a.example/seite", false, false, false, false)]
    public void Unwanted_kinds_are_not_loaded(string link, bool images, bool videos, bool pages, bool expected) =>
        Assert.Equal(expected, new PreviewChoice(images, videos, pages).MayLoad(new Uri(link)));

    [Fact]
    public void Finds_first_usable_link()
    {
        Assert.Equal("https://b.example/x", LinkPreviewLoader.FindLink("schau https://nutzer@a.example/ und https://b.example/x!")?.ToString());
        Assert.Null(LinkPreviewLoader.FindLink("nur Text"));
    }
}

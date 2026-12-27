using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace IrcClient.Core.Tests;

public class ClientCertificateTests
{
    [Fact]
    public void Imports_only_files_with_certificate_and_key()
    {
        var folder = Directory.CreateTempSubdirectory("cert").FullName;
        try
        {
            var source = Path.Combine(folder, "server.pem");
            ClientCertificate.Create(source);
            var target = Path.Combine(folder, "zertifikate");
            var name = ClientCertificate.Import(source, target);
            Assert.Equal(ClientCertificate.Fingerprint(source), ClientCertificate.Fingerprint(Path.Combine(target, name)));

            var wrong = Path.Combine(folder, "falsch.pem");
            File.WriteAllText(wrong, "kein Zertifikat");
            Assert.Throws<IOException>(() => ClientCertificate.Import(wrong, target));
            Assert.Single(Directory.GetFiles(target));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task Connection_shows_the_certificate()
    {
        var folder = Directory.CreateTempSubdirectory("cert").FullName;
        try
        {
            var path = Path.Combine(folder, "client.pem");
            ClientCertificate.Create(path);
            var fingerprint = ClientCertificate.Fingerprint(path);
            Assert.Equal(64, fingerprint.Length);
            if (!OperatingSystem.IsWindows()) Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));

            using var serverCertificate = ClientCertificate.Load(path);
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var server = Task.Run(async () =>
            {
                using var client = await listener.AcceptTcpClientAsync();
                using var tls = new SslStream(client.GetStream());
                await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificate = serverCertificate,
                    ClientCertificateRequired = true,
                    RemoteCertificateValidationCallback = (_, _, _, _) => true,
                });
                return (tls.RemoteCertificate as X509Certificate2)?.GetCertHashString(HashAlgorithmName.SHA256);
            });

            using var shown = ClientCertificate.Load(path);
            await using var connection = new IrcConnection { ServerValidation = (_, _, _, _) => true };
            await connection.ConnectAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port, true, CancellationToken.None, shown);
            Assert.Equal(fingerprint, await server.WaitAsync(TimeSpan.FromSeconds(10)));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Theory]
    [InlineData(":b PAIRED anna libera anna_|:b PAIRED anna", true)]
    [InlineData(":b 464 * :falsch", false)]
    [InlineData(":b 421 * PAIR :Unknown command", false)]
    public async Task Pairs_with_a_bouncer(string answer, bool works)
    {
        var folder = Directory.CreateTempSubdirectory("pair").FullName;
        try
        {
            var path = Path.Combine(folder, "client.pem");
            ClientCertificate.Create(path);
            using var serverCertificate = ClientCertificate.Load(path);
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var server = Task.Run(async () =>
            {
                using var client = await listener.AcceptTcpClientAsync();
                using var tls = new SslStream(client.GetStream());
                await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificate = serverCertificate,
                    ClientCertificateRequired = true,
                    RemoteCertificateValidationCallback = (_, _, _, _) => true,
                });
                using var reader = new StreamReader(tls);
                var sent = await reader.ReadLineAsync();
                await tls.WriteAsync(System.Text.Encoding.UTF8.GetBytes(answer.Replace("|", "\r\n") + "\r\n"));
                await tls.FlushAsync();
                await reader.ReadLineAsync(); // Offen halten, bis der Client auflegt.
                return sent;
            });

            var pairing = BouncerPairing.PairAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port, " ABCDE-FGHJK ", path, "Laptop", (_, _, _, _) => true, CancellationToken.None);
            if (works)
            {
                var result = await pairing;
                Assert.Equal("anna", result.User);
                Assert.Equal(new PairedNetwork("libera", "anna_"), result.Networks.Single());
            }
            else await Assert.ThrowsAsync<IOException>(() => pairing);
            Assert.Equal("PAIR ABCDE-FGHJK :Laptop", await server.WaitAsync(TimeSpan.FromSeconds(10)));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void Missing_file_is_reported() => Assert.Throws<IOException>(() => ClientCertificate.Load("/gibt/es/nicht.pem"));
}

using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace IrcClient.Core.Tests;

public class ClientCertificateTests
{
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

    [Fact]
    public void Missing_file_is_reported() => Assert.Throws<IOException>(() => ClientCertificate.Load("/gibt/es/nicht.pem"));
}

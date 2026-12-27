using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace IrcClient.Core;

/// <summary>
/// Ein selbst erzeugtes Zertifikat, mit dem sich der Client beim Server oder Bouncer ausweist (oft CertFP genannt).
/// Zertifikat und Schlüssel liegen zusammen in einer PEM-Datei, die nur der Nutzer lesen darf.
/// </summary>
public static class ClientCertificate
{
    public static void Create(string path)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=Modern IRC Client", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.2")], false)); // Zur Anmeldung als Client
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(20));

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using var file = new StreamWriter(path, options);
        file.Write(certificate.ExportCertificatePem() + "\n" + key.ExportPkcs8PrivateKeyPem() + "\n");
    }

    /// <summary>Übernimmt eine anderswo erzeugte PEM-Datei mit Zertifikat und Schlüssel, z. B. vom Bouncer.</summary>
    /// <returns>Der Dateiname im Ordner.</returns>
    /// <exception cref="IOException">Die Datei ist kein Zertifikat mit Schlüssel.</exception>
    public static string Import(string source, string folder)
    {
        if (new FileInfo(source) is { Exists: true, Length: > 64 * 1024 })
            throw new IOException(T("Das Client-Zertifikat lässt sich nicht laden: {0}", T("Die Datei ist zu groß.")));
        Load(source).Dispose(); // Erst prüfen, dann übernehmen.

        Directory.CreateDirectory(folder);
        var name = Guid.NewGuid().ToString("N") + ".pem";
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using var file = new StreamWriter(Path.Combine(folder, name), options);
        file.Write(File.ReadAllText(source));
        return name;
    }

    /// <exception cref="IOException">Die Datei fehlt oder ist kein Zertifikat mit Schlüssel.</exception>
    public static X509Certificate2 Load(string path)
    {
        try
        {
            using var pem = X509Certificate2.CreateFromPemFile(path);
            // Windows kann mit dem Schlüssel direkt aus der PEM-Datei kein TLS anbieten.
            return X509CertificateLoader.LoadPkcs12(pem.Export(X509ContentType.Pkcs12), null);
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
        {
            throw new IOException(T("Das Client-Zertifikat lässt sich nicht laden: {0}", ex.Message), ex);
        }
    }

    /// <summary>SHA-256 des Zertifikats, so wie Server und Bouncer ihn hinterlegen.</summary>
    public static string Fingerprint(string path)
    {
        using var certificate = Load(path);
        return certificate.GetCertHashString(HashAlgorithmName.SHA256);
    }
}

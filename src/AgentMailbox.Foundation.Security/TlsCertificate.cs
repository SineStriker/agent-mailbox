using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace AgentMailbox.Foundation.Security;

/// <summary>
/// Creates, stores and loads TLS server certificates in PEM format.
/// </summary>
public static class TlsCertificate
{
    /// <summary>
    /// Creates a self-signed server certificate with an ECDSA P-256 key.
    /// </summary>
    /// <param name="names">The DNS names and IP addresses of the server. The first name is also the subject.</param>
    /// <param name="notBefore">The start of the validity period.</param>
    /// <param name="validity">The length of the validity period.</param>
    /// <returns>The certificate with its private key.</returns>
    /// <exception cref="ArgumentException">Thrown if <paramref name="names"/> is empty or contains an invalid DNS name.</exception>
    public static X509Certificate2 CreateSelfSigned(IReadOnlyList<string> names, DateTimeOffset notBefore, TimeSpan validity)
    {
        if (names.Count == 0)
        {
            throw new ArgumentException("A certificate requires at least one name.", nameof(names));
        }

        var alternativeNames = new SubjectAlternativeNameBuilder();
        foreach (string name in names)
        {
            if (!IsValidName(name))
            {
                throw new ArgumentException($"'{name}' is neither an IP address nor a DNS name.", nameof(names));
            }

            if (IPAddress.TryParse(name, out IPAddress? address))
            {
                alternativeNames.AddIpAddress(address);
            }
            else
            {
                alternativeNames.AddDnsName(name);
            }
        }

        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest(new X500DistinguishedName("CN=" + names[0]), key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        request.CertificateExtensions.Add(alternativeNames.Build());
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        return request.CreateSelfSigned(notBefore, notBefore + validity);
    }

    /// <summary>
    /// Writes the certificate and its private key as PEM files. The key file is created with mode <c>0600</c> on Unix.
    /// </summary>
    /// <exception cref="IOException">Thrown if either file exists.</exception>
    public static void WritePem(X509Certificate2 certificate, string certificatePath, string keyPath)
    {
        using ECDsa key = certificate.GetECDsaPrivateKey() ?? throw new ArgumentException("The certificate has no ECDSA private key.", nameof(certificate));
        var keyOptions = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            keyOptions.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using (var writer = new StreamWriter(new FileStream(keyPath, keyOptions)))
        {
            writer.Write(key.ExportPkcs8PrivateKeyPem());
            writer.Write('\n');
        }

        using (var writer = new StreamWriter(new FileStream(certificatePath, FileMode.CreateNew, FileAccess.Write)))
        {
            writer.Write(certificate.ExportCertificatePem());
            writer.Write('\n');
        }
    }

    /// <summary>
    /// Loads a server certificate and its private key from PEM files.
    /// </summary>
    public static X509Certificate2 LoadPem(string certificatePath, string keyPath)
    {
        using X509Certificate2 pem = X509Certificate2.CreateFromPemFile(certificatePath, keyPath);

        // SslStream on Windows rejects the ephemeral key of a certificate created from PEM. A round trip
        // through PKCS #12 attaches a persisted key and has no effect on other platforms.
        return X509CertificateLoader.LoadPkcs12(pem.Export(X509ContentType.Pkcs12), null);
    }

    /// <summary>
    /// Returns the SHA-256 fingerprint of <paramref name="certificate"/> in upper-case hexadecimal pairs separated by colons.
    /// </summary>
    public static string Fingerprint(X509Certificate certificate) =>
        string.Join(':', certificate.GetCertHash(HashAlgorithmName.SHA256).Select(b => b.ToString("X2", CultureInfo.InvariantCulture)));

    /// <summary>
    /// Returns whether <paramref name="name"/> is an IP address or a DNS name that a certificate can contain.
    /// </summary>
    public static bool IsValidName(string name) => IPAddress.TryParse(name, out _) || IsDnsName(name);

    private static bool IsDnsName(string name) =>
        name.Length is > 0 and <= 253
        && name.Split('.').All(label => label.Length is > 0 and <= 63
            && label.All(c => char.IsAsciiLetterOrDigit(c) || c == '-' || c == '*')
            && !label.StartsWith('-') && !label.EndsWith('-'));
}

using System.Security.Cryptography.X509Certificates;

namespace AgentMailbox.Foundation.Security.Tests;

public sealed class TlsCertificateTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mailbox-tls-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void CreateSelfSigned_ContainsNamesAndServerUsage()
    {
        using X509Certificate2 certificate = TlsCertificate.CreateSelfSigned(["hub.example.org", "192.0.2.7", "localhost"], DateTimeOffset.UtcNow, TimeSpan.FromDays(30));
        Assert.True(certificate.HasPrivateKey);
        Assert.Equal("CN=hub.example.org", certificate.Subject);
        Assert.True(certificate.MatchesHostname("hub.example.org"));
        Assert.True(certificate.MatchesHostname("192.0.2.7"));
        Assert.False(certificate.MatchesHostname("other.example.org"));
        Assert.Contains(certificate.Extensions.OfType<X509EnhancedKeyUsageExtension>().Single().EnhancedKeyUsages.Cast<System.Security.Cryptography.Oid>(), oid => oid.Value == "1.3.6.1.5.5.7.3.1");
    }

    [Theory]
    [InlineData("")]
    [InlineData("bad name")]
    [InlineData("-bad.example")]
    [InlineData("a..b")]
    public void CreateSelfSigned_InvalidName_Throws(string name) =>
        Assert.Throws<ArgumentException>(() => TlsCertificate.CreateSelfSigned([name], DateTimeOffset.UtcNow, TimeSpan.FromDays(1)));

    [Fact]
    public void CreateSelfSigned_NoName_Throws() =>
        Assert.Throws<ArgumentException>(() => TlsCertificate.CreateSelfSigned([], DateTimeOffset.UtcNow, TimeSpan.FromDays(1)));

    [Fact]
    public void WritePem_ThenLoadPem_RoundTrips_AndProtectsKey()
    {
        using X509Certificate2 created = TlsCertificate.CreateSelfSigned(["localhost"], DateTimeOffset.UtcNow, TimeSpan.FromDays(1));
        string cert = Path.Combine(_dir, "hub.crt");
        string key = Path.Combine(_dir, "hub.key");
        TlsCertificate.WritePem(created, cert, key);

        using X509Certificate2 loaded = TlsCertificate.LoadPem(cert, key);
        Assert.True(loaded.HasPrivateKey);
        Assert.Equal(created.Thumbprint, loaded.Thumbprint);
        Assert.Equal(TlsCertificate.Fingerprint(created), TlsCertificate.Fingerprint(loaded));
        Assert.DoesNotContain("PRIVATE KEY", File.ReadAllText(cert), StringComparison.Ordinal);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(key));
        }

        // Existing files are never replaced.
        Assert.Throws<IOException>(() => TlsCertificate.WritePem(created, cert, Path.Combine(_dir, "other.key")));
        Assert.Throws<IOException>(() => TlsCertificate.WritePem(created, Path.Combine(_dir, "other.crt"), key));
    }
}

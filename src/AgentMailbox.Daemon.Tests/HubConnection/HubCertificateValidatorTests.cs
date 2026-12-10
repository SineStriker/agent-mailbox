using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

using AgentMailbox.Daemon.HubConnection;

namespace AgentMailbox.Daemon.Tests.HubConnection;

public sealed class HubCertificateValidatorTests
{
    [Fact]
    public async Task Validate_AcceptsTrustedCertificate()
    {
        using X509Certificate2 server = Create("localhost", DateTimeOffset.UtcNow.AddMinutes(-1), TimeSpan.FromDays(1));
        Assert.True(await HandshakeAsync(server, "localhost", [server]));
    }

    [Fact]
    public async Task Validate_RejectsOtherCertificate()
    {
        using X509Certificate2 server = Create("localhost", DateTimeOffset.UtcNow.AddMinutes(-1), TimeSpan.FromDays(1));
        using X509Certificate2 other = Create("localhost", DateTimeOffset.UtcNow.AddMinutes(-1), TimeSpan.FromDays(1));
        Assert.False(await HandshakeAsync(server, "localhost", [other]));
    }

    [Fact]
    public async Task Validate_RejectsHostNameMismatch()
    {
        using X509Certificate2 server = Create("hub.example.org", DateTimeOffset.UtcNow.AddMinutes(-1), TimeSpan.FromDays(1));
        Assert.False(await HandshakeAsync(server, "localhost", [server]));
    }

    [Fact]
    public async Task Validate_RejectsExpiredCertificate()
    {
        using X509Certificate2 server = Create("localhost", DateTimeOffset.UtcNow.AddDays(-10), TimeSpan.FromDays(1));
        Assert.False(await HandshakeAsync(server, "localhost", [server]));
    }

    [Fact]
    public void Validate_RejectsMissingCertificate()
    {
        using X509Certificate2 server = Create("localhost", DateTimeOffset.UtcNow, TimeSpan.FromDays(1));
        Assert.False(HubCertificateValidator.Validate([server], null, null, SslPolicyErrors.RemoteCertificateNotAvailable));
    }

    /// <summary>
    /// Performs a TLS handshake over loopback in which the client validates with <see cref="HubCertificateValidator.Validate"/>.
    /// </summary>
    private static async Task<bool> HandshakeAsync(X509Certificate2 serverCertificate, string host, X509Certificate2[] trusted)
    {
        using X509Certificate2 server = X509CertificateLoader.LoadPkcs12(serverCertificate.Export(X509ContentType.Pkcs12), null);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        CancellationToken token = TestContext.Current.CancellationToken;

        Task serverSide = Task.Run(async () =>
        {
            using TcpClient accepted = await listener.AcceptTcpClientAsync(token);
            await using var stream = new SslStream(accepted.GetStream());
            try
            {
                await stream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = server }, token);
            }
            catch (Exception ex) when (ex is AuthenticationException or IOException)
            {
            }
        }, token);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port, token);
        var collection = new X509Certificate2Collection(trusted);
        await using var tls = new SslStream(client.GetStream(), false, (_, certificate, chain, errors) => HubCertificateValidator.Validate(collection, certificate, chain, errors));
        bool accepted;
        try
        {
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = host }, token);
            accepted = true;
        }
        catch (AuthenticationException)
        {
            accepted = false;
        }

        client.Close();
        await serverSide;
        return accepted;
    }

    private static X509Certificate2 Create(string name, DateTimeOffset notBefore, TimeSpan validity)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=" + name, key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(name);
        request.CertificateExtensions.Add(names.Build());
        return request.CreateSelfSigned(notBefore, notBefore + validity);
    }
}

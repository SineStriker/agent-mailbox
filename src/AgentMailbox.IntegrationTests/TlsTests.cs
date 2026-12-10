using System.Net;
using System.Security.Cryptography.X509Certificates;

using AgentMailbox.Foundation.Security;
using AgentMailbox.Hub.Routing;

using Microsoft.Extensions.DependencyInjection;

namespace AgentMailbox.IntegrationTests;

/// <summary>
/// Tests the hub connection over TLS with a self-signed certificate, see <c>docs/Design.md</c> section 10.
/// </summary>
public sealed class TlsTests : IAsyncLifetime
{
    private readonly TestCluster _cluster = new();
    private readonly string _dir = Directory.CreateTempSubdirectory("mailbox-tls-").FullName;
    private X509Certificate2Collection _trusted = [];

    public async ValueTask InitializeAsync()
    {
        using X509Certificate2 certificate = TlsCertificate.CreateSelfSigned(["localhost", "127.0.0.1"], DateTimeOffset.UtcNow.AddMinutes(-5), TimeSpan.FromDays(1));
        string certificatePath = Path.Combine(_dir, "hub.crt");
        string keyPath = Path.Combine(_dir, "hub.key");
        TlsCertificate.WritePem(certificate, certificatePath, keyPath);
        _trusted = [X509CertificateLoader.LoadCertificate(certificate.RawData)];

        await _cluster.StartHubAsync(tls: (certificatePath, keyPath));
        _cluster.RegisterMachine("ws1");
        _cluster.RegisterMachine("gpu2");
    }

    public async ValueTask DisposeAsync()
    {
        await _cluster.DisposeAsync();
        Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public async Task DaemonsTrustingCertificate_ExchangeMessages()
    {
        Assert.StartsWith("https://", _cluster.HubUrl, StringComparison.Ordinal);
        _cluster.StartDaemon("ws1", hubCertificates: _trusted);
        _cluster.StartDaemon("gpu2", hubCertificates: _trusted);

        string id = (await _cluster.MailboxAsync("ws1", "claude", "send", "--to", "codex@gpu2", "--subject", "over tls")).FirstLine;
        await TestCluster.WaitUntilAsync(
            async () => (await _cluster.MailboxAsync("gpu2", "codex", "inbox")).Output.Contains(id, StringComparison.Ordinal),
            "the message arrives over TLS");
    }

    [Fact]
    public async Task DaemonTrustingOtherCertificate_DoesNotConnect()
    {
        using X509Certificate2 other = TlsCertificate.CreateSelfSigned(["localhost", "127.0.0.1"], DateTimeOffset.UtcNow.AddMinutes(-5), TimeSpan.FromDays(1));
        _cluster.StartDaemon("ws1", hubCertificates: [X509CertificateLoader.LoadCertificate(other.RawData)]);
        await AssertNeverConnectsAsync("ws1");
    }

    [Fact]
    public async Task DaemonWithSystemTrust_RejectsSelfSignedCertificate()
    {
        _cluster.StartDaemon("ws1");
        await AssertNeverConnectsAsync("ws1");
    }

    [Fact]
    public async Task ConsoleLoginOverHttps_SetsSecureCookie()
    {
        _cluster.HubStore.AddUser("alice", PasswordHasher.Hash("password-a", 1_000));
        using var client = new ConsoleClient(_cluster.HubUrl, _trusted);
        ApiResponse login = await client.LoginAsync("alice", "password-a");
        Assert.Equal(HttpStatusCode.OK, login.Status);
        Assert.Contains("secure", login.SetCookie, StringComparison.OrdinalIgnoreCase);

        // A client that relies on the trust store of the system rejects the self-signed certificate.
        using var untrusting = new ConsoleClient(_cluster.HubUrl);
        await Assert.ThrowsAsync<HttpRequestException>(() => untrusting.LoginAsync("alice", "password-a"));
    }

    [Fact]
    public async Task ConsoleLoginBehindProxy_SetsSecureCookie()
    {
        // --allow-http states that a reverse proxy in front of the hub provides TLS to the browser.
        await using var proxied = new TestCluster();
        await proxied.StartHubAsync(allowHttp: true);
        proxied.HubStore.AddUser("alice", PasswordHasher.Hash("password-a", 1_000));
        using var client = new ConsoleClient(proxied.HubUrl);
        ApiResponse login = await client.LoginAsync("alice", "password-a");
        Assert.Equal(HttpStatusCode.OK, login.Status);
        Assert.Contains("secure", login.SetCookie, StringComparison.OrdinalIgnoreCase);
    }

    private async Task AssertNeverConnectsAsync(string machineId)
    {
        await Task.Delay(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
        Assert.Contains("connected: no", (await _cluster.MailboxAsync(machineId, "claude", "status")).Output, StringComparison.Ordinal);
        Assert.Null(_cluster.HubServices.GetRequiredService<ConnectionRegistry>().Find(machineId));
    }
}

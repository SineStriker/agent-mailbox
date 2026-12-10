namespace AgentMailbox.Hub.Tests;

public sealed class HubOptionsTests
{
    [Theory]
    [InlineData("http://127.0.0.1:8765")]
    [InlineData("http://localhost:8765")]
    [InlineData("http://[::1]:8765")]
    [InlineData("http://127.0.0.1:0;http://localhost:9000")]
    public void Validate_HttpOnLoopback_IsAccepted(string urls) =>
        Assert.Null(new HubOptions("/data", urls).Validate());

    [Theory]
    [InlineData("http://0.0.0.0:8765")]
    [InlineData("http://*:8765")]
    [InlineData("http://+:8765")]
    [InlineData("http://hub.example.org:8765")]
    [InlineData("http://[::]:8765")]
    [InlineData("http://127.0.0.1:8765;http://192.0.2.1:8765")]
    public void Validate_HttpOnOtherAddress_RequiresAllowHttp(string urls)
    {
        Assert.Contains("without TLS", new HubOptions("/data", urls).Validate(), StringComparison.Ordinal);
        Assert.Null(new HubOptions("/data", urls, AllowHttp: true).Validate());
    }

    [Fact]
    public void Validate_Https_RequiresCertificateAndKey()
    {
        Assert.Contains("requires --certificate", new HubOptions("/data", "https://0.0.0.0:8765").Validate(), StringComparison.Ordinal);
        Assert.Contains("together", new HubOptions("/data", "https://0.0.0.0:8765", CertificatePath: "c").Validate(), StringComparison.Ordinal);
        Assert.Contains("together", new HubOptions("/data", "https://0.0.0.0:8765", KeyPath: "k").Validate(), StringComparison.Ordinal);
        Assert.Null(new HubOptions("/data", "https://0.0.0.0:8765", CertificatePath: "c", KeyPath: "k").Validate());
    }

    [Fact]
    public void Validate_CertificateWithoutHttpsUrl_IsRejected() =>
        Assert.Contains("at least one https URL", new HubOptions("/data", "http://127.0.0.1:8765", CertificatePath: "c", KeyPath: "k").Validate(), StringComparison.Ordinal);

    [Theory]
    [InlineData("ftp://127.0.0.1")]
    [InlineData("127.0.0.1:8765")]
    public void Validate_OtherScheme_IsRejected(string urls) =>
        Assert.Contains("must start with", new HubOptions("/data", urls).Validate(), StringComparison.Ordinal);
}

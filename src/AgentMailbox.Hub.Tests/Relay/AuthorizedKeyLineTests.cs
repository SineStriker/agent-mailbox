using AgentMailbox.Hub.Relay;

namespace AgentMailbox.Hub.Tests.Relay;

public sealed class AuthorizedKeyLineTests
{
    private const string Key = "AAAAC3NzaC1lZDI1NTE5AAAAIGnTqTdbRzJ0x8u1lK0vN4m7uR3bH0h6b8iQ2yX2F9cP";

    [Fact]
    public void Create_RestrictsKeyToRelayOfMachine()
    {
        string line = AuthorizedKeyLine.Create($"ssh-ed25519 {Key} alice@ws1\n", "ws1", "/opt/mailbox/mailbox-hub", "/var/lib/mailbox/hub");

        Assert.Equal($"restrict,command=\"'/opt/mailbox/mailbox-hub' relay --machine ws1 --data '/var/lib/mailbox/hub'\" ssh-ed25519 {Key} mailbox-ws1", line);
    }

    [Fact]
    public void Create_PathWithSpace_IsQuotedForTheShell() =>
        Assert.Contains("'/opt/mail box/mailbox-hub' relay", AuthorizedKeyLine.Create($"ssh-ed25519 {Key}", "ws1", "/opt/mail box/mailbox-hub", "/data"), StringComparison.Ordinal);

    [Theory]
    [InlineData("-----BEGIN OPENSSH PRIVATE KEY-----\nb3BlbnNzaC1rZXktdjEAAAAA\n-----END OPENSSH PRIVATE KEY-----\n")]
    [InlineData("ssh-ed25519\n")]
    [InlineData("ssh-dss AAAAB3NzaC1kc3MAAACBAP")]
    [InlineData("ssh-ed25519 not*base64")]
    [InlineData("")]
    public void Create_InvalidPublicKey_Throws(string content) =>
        Assert.Throws<FormatException>(() => AuthorizedKeyLine.Create(content, "ws1", "/opt/mailbox-hub", "/data"));

    [Fact]
    public void Create_SeveralKeys_Throws() =>
        Assert.Throws<FormatException>(() => AuthorizedKeyLine.Create($"ssh-ed25519 {Key} a\nssh-ed25519 {Key} b\n", "ws1", "/opt/mailbox-hub", "/data"));

    [Theory]
    [InlineData("/opt/it's/mailbox-hub")]
    [InlineData("/opt/\"q\"/mailbox-hub")]
    [InlineData("/opt/a\\b/mailbox-hub")]
    [InlineData("/opt/a\nb/mailbox-hub")]
    public void Create_PathThatBreaksQuoting_Throws(string path) =>
        Assert.Throws<FormatException>(() => AuthorizedKeyLine.Create($"ssh-ed25519 {Key}", "ws1", path, "/data"));
}

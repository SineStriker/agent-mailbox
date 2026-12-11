using AgentMailbox.Daemon.Configuration;
using AgentMailbox.Daemon.HubConnection;

namespace AgentMailbox.Daemon.Tests.HubConnection;

public sealed class SshHubConnectorTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("amb-ssh-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private DaemonConfig Load(string toml)
    {
        string path = Path.Combine(_dir, "mailboxd.toml");
        File.WriteAllText(path, toml);
        return DaemonConfig.Load(path);
    }

    [Fact]
    public void Load_SshUrl_ReadsIdentityAndKnownHosts()
    {
        DaemonConfig config = Load("""
            machine_id = "ws1"
            hub_url = "ssh://mailbox@hub.example.org:2222"
            ssh_identity = "keys/ws1"
            ssh_known_hosts = "known hosts"
            """);

        Assert.True(config.UsesSsh);
        Assert.Equal(Path.Combine(_dir, "keys", "ws1"), config.SshIdentity);
        Assert.Equal(Path.Combine(_dir, "known hosts"), config.SshKnownHosts);
        Assert.Equal("ssh", config.SshCommand);
        Assert.Equal("", config.TokenFile);
    }

    [Theory]
    [InlineData("ssh://hub.example.org")]
    [InlineData("ssh://mailbox:secret@hub.example.org")]
    [InlineData("ssh://mailbox@hub.example.org/path")]
    [InlineData("ssh://mailbox@")]
    public void Load_InvalidSshUrl_Throws(string url)
    {
        InvalidDataException ex = Assert.Throws<InvalidDataException>(() => Load($"""
            machine_id = "ws1"
            hub_url = "{url}"
            ssh_identity = "key"
            """));
        Assert.Contains("ssh://user@host", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_SshUrlWithoutIdentity_Throws() =>
        Assert.Contains("ssh_identity", Assert.Throws<InvalidDataException>(() => Load("""
            machine_id = "ws1"
            hub_url = "ssh://mailbox@hub"
            """)).Message, StringComparison.Ordinal);

    [Theory]
    [InlineData("token_file = \"token\"")]
    [InlineData("hub_certificate = \"hub.crt\"")]
    public void Load_SshUrlWithWebSocketSetting_Throws(string setting) =>
        Assert.Throws<InvalidDataException>(() => Load($"""
            machine_id = "ws1"
            hub_url = "ssh://mailbox@hub"
            ssh_identity = "key"
            {setting}
            """));

    [Fact]
    public void Arguments_FixOptionsAndIgnoreUserConfiguration()
    {
        DaemonConfig config = Load("""
            machine_id = "ws1"
            hub_url = "ssh://mailbox@hub.example.org:2222"
            ssh_identity = "key"
            ssh_known_hosts = "known hosts"
            """);

        IReadOnlyList<string> arguments = SshHubConnector.Arguments(config);

        Assert.Equal(["-T", "-F", "none"], arguments.Take(3));
        foreach (string option in new[] { "BatchMode=yes", "IdentitiesOnly=yes", "StrictHostKeyChecking=yes", "ClearAllForwardings=yes" })
        {
            Assert.Contains(option, arguments);
        }

        Assert.Equal(Path.Combine(_dir, "key"), arguments[arguments.ToList().IndexOf("-i") + 1]);
        Assert.Contains($"UserKnownHostsFile=\"{Path.Combine(_dir, "known hosts")}\"", arguments);
        Assert.Equal("2222", arguments[arguments.ToList().IndexOf("-p") + 1]);

        // The destination follows "--", and no remote command follows the destination.
        Assert.Equal(["--", "mailbox@hub.example.org"], arguments.TakeLast(2));
    }

    [Fact]
    public void Arguments_DefaultPortAndKnownHosts_AreOmitted()
    {
        DaemonConfig config = Load("""
            machine_id = "ws1"
            hub_url = "ssh://mailbox@hub"
            ssh_identity = "key"
            """);

        IReadOnlyList<string> arguments = SshHubConnector.Arguments(config);

        Assert.DoesNotContain("-p", arguments);
        Assert.DoesNotContain(arguments, a => a.StartsWith("UserKnownHostsFile", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ConnectAsync_MissingIdentity_ThrowsWithoutStartingSsh()
    {
        DaemonConfig config = Load($"""
            machine_id = "ws1"
            hub_url = "ssh://mailbox@hub"
            ssh_identity = "missing"
            ssh_command = '{Path.Combine(_dir, "must-not-run")}'
            """);

        InvalidDataException ex = await Assert.ThrowsAsync<InvalidDataException>(() => new SshHubConnector(config, DaemonLog.Null).ConnectAsync(TestContext.Current.CancellationToken));
        Assert.Contains("does not exist", ex.Message, StringComparison.Ordinal);
    }
}

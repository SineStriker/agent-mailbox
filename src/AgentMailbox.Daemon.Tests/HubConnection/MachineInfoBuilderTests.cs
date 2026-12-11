using AgentMailbox.Daemon.HubConnection;
using AgentMailbox.Protocol.Agents;

namespace AgentMailbox.Daemon.Tests.HubConnection;

/// <summary>
/// Tests the version that the daemon reports to the hub.
/// </summary>
public sealed class MachineInfoBuilderTests
{
    [Theory]
    [InlineData("1.0.0+f5555a668cb9427646ae519df5a9fc1c84c7b2eb", "1.0.0+f5555a668cb9")]
    [InlineData("1.0.0+f5555a6", "1.0.0+f5555a6")]
    [InlineData("1.2.3-rc.1", "1.2.3-rc.1")]
    [InlineData("", "2.1.0")]
    [InlineData(null, "2.1.0")]
    public void Version_ShortensTheCommit(string? informational, string expected) =>
        Assert.Equal(expected, MachineInfoBuilder.Version(informational, new Version(2, 1, 0, 0)));

    [Fact]
    public void DaemonVersion_IsAcceptedByTheHub()
    {
        string version = MachineInfoBuilder.DaemonVersion();

        Assert.True(AgentProfileRules.IsToken(version), version);
        Assert.Contains("+", version, StringComparison.Ordinal);
    }
}

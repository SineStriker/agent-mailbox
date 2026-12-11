using System.IO.Pipelines;
using System.Runtime.Versioning;
using System.Text;

using AgentMailbox.Hub.Relay;
using AgentMailbox.Hub.Routing;
using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Frames;
using AgentMailbox.Protocol.Serialization;
using AgentMailbox.Protocol.Transport;

using Microsoft.Extensions.DependencyInjection;

namespace AgentMailbox.IntegrationTests;

/// <summary>
/// Tests the SSH transport through <c>mailbox-hub relay</c> and the local socket of the hub, see <c>docs/Design.md</c> section 10.
/// A script replaces ssh, therefore everything except sshd itself is exercised.
/// </summary>
[UnsupportedOSPlatform("windows")]
public sealed class SshTransportTests : IAsyncLifetime
{
    private readonly TestCluster _cluster = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string HubSocket => Path.Combine(_cluster.HubDataDirectory, "hub.sock");

    public async ValueTask InitializeAsync()
    {
        await _cluster.StartHubAsync();
        _cluster.RegisterMachine("ws1");
        _cluster.RegisterMachine("gpu2");
        await TestCluster.WaitUntilAsync(() => Task.FromResult(File.Exists(HubSocket)), "the hub listens on its local socket");
    }

    public ValueTask DisposeAsync() => _cluster.DisposeAsync();

    [UnixFact]
    public void HubSocket_IsReadableAndWritableByOwnerOnly()
    {
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(HubSocket));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(_cluster.HubDataDirectory));
    }

    [UnixFact]
    public async Task SshDaemon_ExchangesMessagesWithWebSocketDaemon()
    {
        _cluster.StartSshDaemon("ws1");
        _cluster.StartDaemon("gpu2");
        await WaitConnectedAsync("ws1");

        string id = (await _cluster.MailboxAsync("ws1", "claude", "send", "--to", "codex@gpu2", "--subject", "over ssh")).FirstLine;
        await WaitForInboxAsync("gpu2", "codex", id);

        string reply = (await _cluster.MailboxAsync("gpu2", "codex", "reply", id, "--body", "back over websocket")).FirstLine;
        await WaitForInboxAsync("ws1", "claude", reply);
    }

    [UnixFact]
    public async Task SshDaemon_ReconnectsAfterHubRestart()
    {
        _cluster.StartSshDaemon("ws1");
        await WaitConnectedAsync("ws1");

        await _cluster.StopHubAsync();
        await _cluster.StartHubAsync();
        await WaitConnectedAsync("ws1");
    }

    [UnixFact]
    public async Task RelayForUnregisteredMachine_IsRejected()
    {
        _cluster.StartSshDaemon("ws1", relayMachine: "ws9");
        await AssertNeverConnectsAsync("ws1");
        Assert.Null(Registry.Find("ws9"));
    }

    [UnixFact]
    public async Task RelayForOtherMachine_DaemonRefusesConnection()
    {
        // The forced command, not the daemon, determines the machine. The daemon detects the mismatch from hello.
        _cluster.StartSshDaemon("ws1", relayMachine: "gpu2");
        await AssertNeverConnectsAsync("ws1");
    }

    [UnixFact]
    public async Task Relay_SendsHelloForForcedMachine()
    {
        await using RelayConnection relay = RelayConnection.Start(HubSocket, "gpu2");
        await relay.WriteLineAsync("{\"protocol\":" + ProtocolConstants.ProtocolVersion + "}");
        Assert.Equal(new HelloFrame("gpu2", ProtocolConstants.ProtocolVersion), await relay.ReceiveAsync());
        Assert.NotNull(Registry.Find("gpu2"));
    }

    [UnixFact]
    public async Task Relay_UnregisteredMachine_IsRejected()
    {
        await using RelayConnection relay = RelayConnection.Start(HubSocket, "ws9");
        await relay.WriteLineAsync("{\"protocol\":" + ProtocolConstants.ProtocolVersion + "}");
        Assert.Equal(ErrorCodes.Unauthorized, Assert.IsType<ErrorFrame>(await relay.ReceiveAsync()).Code);
        Assert.Null(await relay.ReceiveAsync());
        Assert.Null(Registry.Find("ws9"));
    }

    [UnixFact]
    public async Task Relay_OtherProtocolVersion_IsRejected()
    {
        await using RelayConnection relay = RelayConnection.Start(HubSocket, "gpu2");
        await relay.WriteLineAsync("{\"protocol\":3}");
        Assert.Equal(ErrorCodes.Unsupported, Assert.IsType<ErrorFrame>(await relay.ReceiveAsync()).Code);
        Assert.Null(await relay.ReceiveAsync());
        Assert.Equal(0, await relay.ExitCode);
    }

    [UnixTheory]
    [InlineData("not json")]
    [InlineData("{\"machine\":\"gpu2\"}")]
    public async Task Relay_InvalidPreamble_IsRejected(string preamble)
    {
        await using RelayConnection relay = RelayConnection.Start(HubSocket, "gpu2");
        await relay.WriteLineAsync(preamble);
        Assert.Equal(ErrorCodes.InvalidRequest, Assert.IsType<ErrorFrame>(await relay.ReceiveAsync()).Code);
        Assert.Equal(1, await relay.ExitCode);
        Assert.Null(Registry.Find("gpu2"));
    }

    [UnixFact]
    public async Task Relay_HubNotRunning_ReportsHubUnavailable()
    {
        await using RelayConnection relay = RelayConnection.Start(Path.Combine(_cluster.HubDataDirectory, "missing.sock"), "gpu2");
        await relay.WriteLineAsync("{\"protocol\":" + ProtocolConstants.ProtocolVersion + "}");
        Assert.Equal(ErrorCodes.HubUnavailable, Assert.IsType<ErrorFrame>(await relay.ReceiveAsync()).Code);
        Assert.Equal(1, await relay.ExitCode);
    }

    [UnixFact]
    public async Task Relay_InvalidMachine_ExitsWithUsageError()
    {
        await using RelayConnection relay = RelayConnection.Start(HubSocket, "../gpu2");
        Assert.Equal(2, await relay.ExitCode);
    }

    private ConnectionRegistry Registry => _cluster.HubServices.GetRequiredService<ConnectionRegistry>();

    private Task WaitConnectedAsync(string machineId) => TestCluster.WaitUntilAsync(
        async () => (await _cluster.MailboxAsync(machineId, "claude", "status")).Output.Contains("connected: yes", StringComparison.Ordinal),
        $"{machineId} connects over SSH");

    private Task WaitForInboxAsync(string machine, string agent, string id) => TestCluster.WaitUntilAsync(
        async () => (await _cluster.MailboxAsync(machine, agent, "inbox")).Output.Contains(id, StringComparison.Ordinal),
        $"the message reaches {agent}@{machine}");

    private async Task AssertNeverConnectsAsync(string machineId)
    {
        await Task.Delay(TimeSpan.FromSeconds(2), Token);
        Assert.Contains("connected: no", (await _cluster.MailboxAsync(machineId, "claude", "status")).Output, StringComparison.Ordinal);
        Assert.Null(Registry.Find(machineId));
    }

    /// <summary>
    /// Runs <see cref="RelayCommand"/> in process, with pipes in place of the standard input and output of ssh.
    /// </summary>
    private sealed class RelayConnection : IAsyncDisposable
    {
        private readonly Pipe _toRelay = new();
        private readonly Pipe _fromRelay = new();
        private readonly StreamFrameChannel _frames;

        private RelayConnection(string socketPath, string machine)
        {
            Stream input = _toRelay.Reader.AsStream();
            Stream output = _fromRelay.Writer.AsStream();
            ExitCode = Task.Run(async () =>
            {
                try
                {
                    return await RelayCommand.RunAsync(socketPath, machine, input, output, TextWriter.Null, Token);
                }
                finally
                {
                    await _fromRelay.Writer.CompleteAsync();
                }
            });
            _frames = new StreamFrameChannel(_fromRelay.Reader.AsStream(), Stream.Null);
        }

        public Task<int> ExitCode { get; }

        public static RelayConnection Start(string socketPath, string machine) => new(socketPath, machine);

        public async Task WriteLineAsync(string line)
        {
            await _toRelay.Writer.WriteAsync(Encoding.UTF8.GetBytes(line + "\n"), Token);
        }

        public Task<Frame?> ReceiveAsync() => _frames.ReceiveAsync(Token).WaitAsync(TimeSpan.FromSeconds(10), Token);

        public async ValueTask DisposeAsync()
        {
            await _toRelay.Writer.CompleteAsync();
            await ExitCode.WaitAsync(TimeSpan.FromSeconds(10));
            await _frames.DisposeAsync();
        }
    }
}

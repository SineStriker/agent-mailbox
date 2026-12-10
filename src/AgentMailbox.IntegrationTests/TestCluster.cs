using AgentMailbox.Cli;
using AgentMailbox.Cli.Commands;
using AgentMailbox.Daemon;
using AgentMailbox.Daemon.Configuration;
using AgentMailbox.Hub;
using AgentMailbox.Hub.Authentication;
using AgentMailbox.Hub.Review;
using AgentMailbox.Hub.Storage;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AgentMailbox.IntegrationTests;

/// <summary>
/// Runs a hub and any number of daemons in the test process, each with its own directory and socket.
/// </summary>
internal sealed class TestCluster : IAsyncDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("amb-").FullName;
    private readonly Dictionary<string, RunningDaemon> _daemons = new(StringComparer.Ordinal);
    private WebApplication? _hub;

    /// <summary>
    /// The base URL of the running hub.
    /// </summary>
    public string HubUrl { get; private set; } = "";

    /// <summary>
    /// Starts the hub on a free loopback port.
    /// </summary>
    /// <param name="webRoot">The directory of the console files. Default: an empty directory.</param>
    public async Task StartHubAsync(string? webRoot = null)
    {
        _hub = HubApplication.Create(
            new HubOptions(Path.Combine(_root, "hub"), "http://127.0.0.1:0", webRoot ?? Directory.CreateDirectory(Path.Combine(_root, "wwwroot")).FullName),
            logging => logging.ClearProviders());
        await _hub.StartAsync();
        HubUrl = _hub.Services.GetRequiredService<IServer>().Features.GetRequiredFeature<IServerAddressesFeature>().Addresses.Single();
    }

    /// <summary>
    /// Registers <paramref name="machineId"/> on the hub and writes its token file.
    /// </summary>
    public void RegisterMachine(string machineId)
    {
        string token = MachineToken.Generate();
        Assert.True(Hub.Services.GetRequiredService<HubStore>().AddMachine(machineId, MachineToken.Hash(token)));
        string dir = MachineDirectory(machineId);
        File.WriteAllText(Path.Combine(dir, "token"), token);
    }

    /// <summary>
    /// Starts the daemon of a registered machine.
    /// </summary>
    public RunningDaemon StartDaemon(string machineId)
    {
        string dir = MachineDirectory(machineId);
        var config = new DaemonConfig(
            machineId,
            DaemonConfig.ToWebSocketUri(HubUrl),
            Path.Combine(dir, "token"),
            Path.Combine(dir, "mailbox.sock"),
            Path.Combine(dir, "data"));
        var host = new DaemonHost(config, DaemonLog.Null);
        var stop = new CancellationTokenSource();
        var daemon = new RunningDaemon(config, host, stop, host.RunAsync(stop.Token));
        _daemons[machineId] = daemon;
        return daemon;
    }

    /// <summary>
    /// Stops the daemon of <paramref name="machineId"/> and waits until it has stopped.
    /// </summary>
    public async Task StopDaemonAsync(string machineId)
    {
        if (_daemons.Remove(machineId, out RunningDaemon? daemon))
        {
            await daemon.DisposeAsync();
        }
    }

    /// <summary>
    /// Runs a <c>mailbox</c> command against the daemon of <paramref name="machineId"/> as <paramref name="agent"/>.
    /// </summary>
    public async Task<CliResult> MailboxAsync(string machineId, string agent, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        string socket = Path.Combine(MachineDirectory(machineId), "mailbox.sock");
        string[] fullArgs = [.. args, "--as", agent, "--socket", socket];
        int exitCode = await new MailboxCommands(output, error, TextReader.Null).RunAsync(fullArgs, TestContext.Current.CancellationToken);
        return new CliResult(exitCode, output.ToString(), error.ToString());
    }

    /// <summary>
    /// Runs <c>mailbox review</c> with <paramref name="args"/> against the daemon of <paramref name="machineId"/>, reading input from <paramref name="terminal"/>.
    /// </summary>
    public async Task<CliResult> ReviewAsync(string machineId, ITerminal terminal, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        string socket = Path.Combine(MachineDirectory(machineId), "mailbox.sock");
        string[] fullArgs = ["review", .. args, "--socket", socket];
        int exitCode = await new MailboxCommands(output, error, TextReader.Null, terminal).RunAsync(fullArgs, TestContext.Current.CancellationToken);
        return new CliResult(exitCode, output.ToString(), error.ToString());
    }

    /// <summary>
    /// Polls <paramref name="condition"/> until it holds or 10 seconds pass.
    /// </summary>
    public static async Task WaitUntilAsync(Func<Task<bool>> condition, string description)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            if (await condition())
            {
                return;
            }

            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        Assert.Fail($"Timed out waiting until {description}.");
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        foreach (RunningDaemon daemon in _daemons.Values)
        {
            await daemon.DisposeAsync();
        }

        if (_hub is not null)
        {
            await _hub.StopAsync();
            await _hub.DisposeAsync();
        }

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_root, recursive: true);
    }

    /// <summary>
    /// Returns the path of the token file of <paramref name="machineId"/>.
    /// </summary>
    public string TokenPath(string machineId) => Path.Combine(MachineDirectory(machineId), "token");

    /// <summary>
    /// The store of the running hub.
    /// </summary>
    public HubStore HubStore => Hub.Services.GetRequiredService<HubStore>();

    /// <summary>
    /// The review service of the running hub.
    /// </summary>
    public ReviewService Review => Hub.Services.GetRequiredService<ReviewService>();

    private WebApplication Hub => _hub ?? throw new InvalidOperationException("The hub is not started.");

    private string MachineDirectory(string machineId) => Directory.CreateDirectory(Path.Combine(_root, machineId)).FullName;
}

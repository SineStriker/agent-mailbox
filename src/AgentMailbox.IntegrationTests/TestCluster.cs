using System.Runtime.Versioning;
using System.Security.Cryptography.X509Certificates;

using AgentMailbox.Cli;
using AgentMailbox.Cli.Commands;
using AgentMailbox.Daemon;
using AgentMailbox.Daemon.Configuration;
using AgentMailbox.FileSystem.Roots;
using AgentMailbox.Hub;
using AgentMailbox.Hub.Authentication;
using AgentMailbox.Hub.Review;
using AgentMailbox.Hub.Storage;
using AgentMailbox.Protocol.Files;
using AgentMailbox.Protocol.Local;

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
    /// The authorized_keys file that the console of the test hub checks. The file does not exist until a test writes it.
    /// </summary>
    public string AuthorizedKeysPath => Path.Combine(_root, "authorized_keys");

    /// <summary>
    /// Starts the hub on a free loopback port.
    /// </summary>
    /// <param name="webRoot">The directory of the console files. Default: an empty directory.</param>
    /// <param name="fileRequestTimeout">The time the hub waits for the target of a file request. Default: the hub default.</param>
    /// <param name="time">The clock of the hub. Default: the system clock.</param>
    /// <param name="tls">The PEM files of the certificate and key. If set, the hub listens on https.</param>
    /// <param name="allowHttp">The value of <see cref="HubOptions.AllowHttp"/>.</param>
    /// <param name="reviewNotifyInterval">The value of <see cref="HubOptions.ReviewNotifyInterval"/>.</param>
    public async Task StartHubAsync(string? webRoot = null, TimeSpan? fileRequestTimeout = null, TimeProvider? time = null, (string Certificate, string Key)? tls = null, bool allowHttp = false, TimeSpan? reviewNotifyInterval = null)
    {
        _hub = HubApplication.Create(
            new HubOptions(
                Path.Combine(_root, "hub"),
                tls is null ? "http://127.0.0.1:0" : "https://127.0.0.1:0",
                webRoot ?? Directory.CreateDirectory(Path.Combine(_root, "wwwroot")).FullName,
                fileRequestTimeout,
                tls?.Certificate,
                tls?.Key,
                allowHttp,
                reviewNotifyInterval,
                AuthorizedKeysPath),
            logging => logging.ClearProviders(),
            time);
        await _hub.StartAsync();
        HubUrl = _hub.Services.GetRequiredService<IServer>().Features.GetRequiredFeature<IServerAddressesFeature>().Addresses.Single();
    }

    /// <summary>
    /// Stops the hub. The daemons keep running and try to reconnect.
    /// </summary>
    public async Task StopHubAsync()
    {
        if (_hub is not null)
        {
            await _hub.StopAsync();
            await _hub.DisposeAsync();
            _hub = null;
        }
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
    /// Writes <paramref name="token"/> to the token file that <see cref="StartDaemon"/> reads for <paramref name="machineId"/>.
    /// </summary>
    public void WriteToken(string machineId, string token) => File.WriteAllText(Path.Combine(MachineDirectory(machineId), "token"), token);

    /// <summary>
    /// Starts the daemon of a registered machine.
    /// </summary>
    /// <param name="machineId">The machine.</param>
    /// <param name="roots">The roots that file operations may access. Default: none.</param>
    /// <param name="maxRequestsPerMinute">The limit of file requests per machine and minute.</param>
    /// <param name="wakeDelay">The merge window of wake commands. Default: <see cref="DaemonConfig.DefaultWakeDelay"/>.</param>
    /// <param name="hubCertificates">The certificates that the hub certificate must chain to. Default: the trust store of the system.</param>
    /// <param name="wakeRetry">The interval between retries of a failed wake command. Default: no retry.</param>
    public RunningDaemon StartDaemon(string machineId, IReadOnlyList<RootOptions>? roots = null, int maxRequestsPerMinute = DaemonConfig.DefaultMaxRequestsPerMinute, TimeSpan? wakeDelay = null, X509Certificate2Collection? hubCertificates = null, TimeSpan? wakeRetry = null)
    {
        string dir = MachineDirectory(machineId);
        var config = new DaemonConfig(
            machineId,
            DaemonConfig.ToWebSocketUri(HubUrl),
            Path.Combine(dir, "token"),
            Path.Combine(dir, "mailbox.sock"),
            Path.Combine(dir, "data"),
            roots,
            MaxRequestsPerMinute: maxRequestsPerMinute,
            WakeDelay: wakeDelay,
            HubCertificates: hubCertificates,
            WakeRetryInterval: wakeRetry);
        var host = new DaemonHost(config, DaemonLog.Null);
        var stop = new CancellationTokenSource();
        var daemon = new RunningDaemon(config, host, stop, host.RunAsync(stop.Token));
        _daemons[machineId] = daemon;
        return daemon;
    }

    /// <summary>
    /// Returns the data directory of the hub, which holds its local socket.
    /// </summary>
    public string HubDataDirectory => Path.Combine(_root, "hub");

    /// <summary>
    /// Starts the daemon of <paramref name="machineId"/> over the SSH transport. A script replaces ssh and runs
    /// <c>mailbox-hub relay</c> directly, as the forced command of the hub host would.
    /// </summary>
    /// <param name="machineId">The machine of the daemon.</param>
    /// <param name="relayMachine">The machine in the forced command. Default: <paramref name="machineId"/>.</param>
    [UnsupportedOSPlatform("windows")]
    public RunningDaemon StartSshDaemon(string machineId, string? relayMachine = null)
    {
        string dir = MachineDirectory(machineId);
        string key = Path.Combine(dir, "ssh_key");
        File.WriteAllText(key, "not used by the script\n");
        string script = Path.Combine(dir, "fake-ssh");
        string hub = Path.Combine(AppContext.BaseDirectory, "mailbox-hub");
        File.WriteAllText(script, $"#!/bin/sh\nexec '{hub}' relay --machine {relayMachine ?? machineId} --data '{HubDataDirectory}'\n");
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var config = new DaemonConfig(
            machineId,
            new Uri("ssh://mailbox@hub.test"),
            "",
            Path.Combine(dir, "mailbox.sock"),
            Path.Combine(dir, "data"),
            SshIdentity: key,
            SshCommand: script);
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
    public Task<CliResult> MailboxAsync(string machineId, string agent, params string[] args) => MailboxAsync(machineId, agent, TextReader.Null, args);

    /// <summary>
    /// Runs a <c>mailbox</c> command against the daemon of <paramref name="machineId"/> as <paramref name="agent"/>, with <paramref name="input"/> as standard input.
    /// </summary>
    public async Task<CliResult> MailboxAsync(string machineId, string agent, TextReader input, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        string socket = Path.Combine(MachineDirectory(machineId), "mailbox.sock");
        // The global options precede the command, because every word after '--' belongs to a wake command.
        string[] fullArgs = ["--as", agent, "--socket", socket, .. args];
        int exitCode = await new MailboxCommands(output, error, input).RunAsync(fullArgs, TestContext.Current.CancellationToken);
        return new CliResult(exitCode, output.ToString(), error.ToString());
    }

    /// <summary>
    /// Sends a file request of <paramref name="agent"/> to the daemon of <paramref name="machineId"/>, for an operation on <paramref name="target"/>.
    /// </summary>
    public async Task<LocalResponse> FileAsync(string machineId, string agent, string target, FileQuery query)
    {
        string socket = Path.Combine(MachineDirectory(machineId), "mailbox.sock");
        await using LocalClient client = await LocalClient.ConnectAsync(socket, TestContext.Current.CancellationToken);
        return await client.SendAsync(new FileRequest(agent, target, query), TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// Returns the directory of <paramref name="machineId"/>, which holds its token, socket and data directory.
    /// </summary>
    public string DirectoryOf(string machineId) => MachineDirectory(machineId);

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

    /// <summary>
    /// The services of the running hub.
    /// </summary>
    public IServiceProvider HubServices => Hub.Services;

    private WebApplication Hub => _hub ?? throw new InvalidOperationException("The hub is not started.");

    private string MachineDirectory(string machineId) => Directory.CreateDirectory(Path.Combine(_root, machineId)).FullName;
}

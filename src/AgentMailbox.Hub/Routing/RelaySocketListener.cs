using System.Net.Sockets;

using AgentMailbox.Hub.Storage;
using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Frames;
using AgentMailbox.Protocol.Serialization;
using AgentMailbox.Protocol.Transport;

namespace AgentMailbox.Hub.Routing;

/// <summary>
/// Accepts the connections of <c>mailbox-hub relay</c> on the local socket of the hub, see <c>docs/Design.md</c> section 10.
/// </summary>
/// <remarks>
/// The socket file has mode <c>0600</c> inside the data directory of mode <c>0700</c>, therefore only the
/// system user of the hub can connect. The hub accepts the machine named in the <see cref="RelayHeader"/>
/// because only the relay, started by the forced command of an SSH key, writes that header.
/// </remarks>
internal sealed class RelaySocketListener : BackgroundService
{
    /// <summary>
    /// The time within which a relay must send its header.
    /// </summary>
    public static readonly TimeSpan HeaderTimeout = TimeSpan.FromSeconds(10);

    private readonly HubOptions _options;
    private readonly HubStore _store;
    private readonly IServiceProvider _services;
    private readonly ILogger<RelaySocketListener> _logger;

    public RelaySocketListener(HubOptions options, HubStore store, IServiceProvider services, ILogger<RelaySocketListener> logger)
    {
        _options = options;
        _store = store;
        _services = services;
        _logger = logger;
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string path = _options.RelaySocketPath;
        Socket listener;
        try
        {
            // A socket file left by a hub that did not shut down cleanly blocks bind.
            File.Delete(path);
            listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            listener.Bind(new UnixDomainSocketEndPoint(path));
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            listener.Listen(16);
        }
        catch (Exception ex) when (ex is SocketException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            _logger.LogWarning("The SSH transport is unavailable: cannot listen on {Path}: {Reason}", path, ex.Message);
            return;
        }

        try
        {
            while (true)
            {
                Socket client = await listener.AcceptAsync(stoppingToken);
                _ = ServeAsync(client, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        finally
        {
            listener.Dispose();
            File.Delete(path);
        }
    }

    private async Task ServeAsync(Socket client, CancellationToken stoppingToken)
    {
        await using var stream = new NetworkStream(client, ownsSocket: true);
        var lines = new JsonLineChannel(stream);
        await using var channel = new StreamFrameChannel(stream, stream, lines);
        try
        {
            RelayHeader? header;
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken))
            {
                timeout.CancelAfter(HeaderTimeout);
                header = await lines.ReadAsync(ProtocolJsonContext.Default.RelayHeader, timeout.Token);
            }

            if (header is null)
            {
                return;
            }

            if (header.Protocol != ProtocolConstants.ProtocolVersion)
            {
                await channel.SendAsync(new ErrorFrame(ErrorCodes.Unsupported,
                    $"The daemon uses protocol version {header.Protocol}, but the hub uses version {ProtocolConstants.ProtocolVersion}."), stoppingToken);
                return;
            }

            if (!Identifier.IsValid(header.Machine) || !_store.ListMachines().Contains(header.Machine))
            {
                _logger.LogWarning("Rejected relay connection for unknown machine {Machine}", header.Machine);
                await channel.SendAsync(new ErrorFrame(ErrorCodes.Unauthorized, $"Machine '{header.Machine}' is not registered on the hub."), stoppingToken);
                return;
            }

            await SessionHost.RunAsync(_services, new HubSession(header.Machine, channel), "SSH", () => Task.CompletedTask, stoppingToken);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or OperationCanceledException)
        {
            _logger.LogInformation("Relay connection ended: {Reason}", ex.Message);
        }
    }
}

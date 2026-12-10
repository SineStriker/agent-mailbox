using AgentMailbox.Daemon.Configuration;
using AgentMailbox.Protocol.Transport;

namespace AgentMailbox.Daemon.HubConnection;

/// <summary>
/// Opens the frame channel to the hub over the transport selected by <c>hub_url</c>, see <c>docs/Design.md</c> section 10.
/// </summary>
internal abstract class HubConnector
{
    /// <summary>
    /// Describes the destination for the log, without credentials.
    /// </summary>
    public abstract string Description { get; }

    /// <summary>
    /// Returns the connector for the transport of <paramref name="config"/>.
    /// </summary>
    public static HubConnector Create(DaemonConfig config, DaemonLog log) =>
        config.UsesSsh ? new SshHubConnector(config, log) : new WebSocketHubConnector(config);

    /// <summary>
    /// Connects and returns a channel that is ready to receive the <c>hello</c> frame. The caller disposes the channel.
    /// </summary>
    public abstract Task<FrameChannel> ConnectAsync(CancellationToken cancellationToken);
}

using System.Net.Sockets;

using AgentMailbox.Daemon.Configuration;
using AgentMailbox.Daemon.HubConnection;
using AgentMailbox.Daemon.LocalServer;
using AgentMailbox.Daemon.Storage;

namespace AgentMailbox.Daemon;

/// <summary>
/// Composes and runs the components of the daemon.
/// </summary>
internal sealed class DaemonHost : IDisposable
{
    private readonly DaemonStore _store;
    private readonly LocalSocketServer _server;

    /// <summary>
    /// Opens the store and prepares the components for <paramref name="config"/>.
    /// </summary>
    public DaemonHost(DaemonConfig config, DaemonLog log)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(config.DataDirectory);
        }
        else
        {
            Directory.CreateDirectory(config.DataDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        _store = new DaemonStore(config.DatabasePath, new MessageFileExport(config.DataDirectory, log));
        _store.ExportMissing();
        Hub = new HubClient(config, _store, log);
        _server = new LocalSocketServer(config.SocketPath, new RequestHandler(config, _store, Hub), log);
    }

    /// <summary>
    /// The connection to the hub.
    /// </summary>
    public HubClient Hub { get; }

    /// <summary>
    /// Binds the local socket, then runs the hub connection and the local server until <paramref name="cancellationToken"/> is canceled.
    /// </summary>
    /// <remarks>
    /// The socket is bound before the method returns its task, therefore a caller can connect as soon as the method returns.
    /// </remarks>
    /// <exception cref="IOException">Thrown if another daemon is listening on the socket.</exception>
    public Task RunAsync(CancellationToken cancellationToken)
    {
        Socket listener = _server.Bind();
        return Task.WhenAll(Hub.RunAsync(cancellationToken), _server.RunAsync(listener, cancellationToken));
    }

    /// <inheritdoc />
    public void Dispose() => _store.Dispose();
}

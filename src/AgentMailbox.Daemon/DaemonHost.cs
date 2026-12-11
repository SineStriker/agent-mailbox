using System.ComponentModel;
using System.Net.Sockets;

using AgentMailbox.Daemon.Configuration;
using AgentMailbox.Daemon.Files;
using AgentMailbox.Daemon.HubConnection;
using AgentMailbox.Daemon.LocalServer;
using AgentMailbox.Daemon.Notification;
using AgentMailbox.Daemon.Storage;
using AgentMailbox.Daemon.Wake;
using AgentMailbox.FileSystem.Roots;

namespace AgentMailbox.Daemon;

/// <summary>
/// Composes and runs the components of the daemon.
/// </summary>
internal sealed class DaemonHost : IDisposable
{
    private readonly DaemonStore _store;
    private readonly LocalSocketServer _server;
    private readonly WakeService _wake;
    private readonly IDisposable? _icon;

    /// <summary>
    /// Opens the store, resolves the roots and prepares the components for <paramref name="config"/>.
    /// </summary>
    /// <exception cref="FileSystem.FileSystemException">Thrown if a root cannot be resolved, or roots are configured on a platform without file operations.</exception>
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

        // The roots are resolved once at startup, see docs/FileTool.md section 3.
        RootSet roots = config.RootOptions.Count == 0 ? RootSet.Empty : RootSet.Create(config.RootOptions);
        var files = new FileService(roots, config.Limits, config.MaxRequestsPerMinute, new AuditLog(config.AuditLogPath, log), TimeProvider.System);

        _store = new DaemonStore(config.DatabasePath, new MessageFileExport(config.DataDirectory, log));
        _store.ExportMissing();
        Hub = new HubClient(config, _store, files, log);
        DesktopNotifier? notifier = config.DesktopNotifications || config.WakeFailureNotifications
            ? new DesktopNotifier(config.MachineId, log, CreateIcon(config, log))
            : null;
        _icon = notifier?.Icon;
        _wake = new WakeService(_store, config.WakeLogDirectory, config.WakeDelayOrDefault, log,
            config.WakeFailureNotifications ? notifier!.ShowWakeFailure : null, config.WakeRetryInterval);
        if (config.WakeFailureNotifications)
        {
            log.Info("Wake failure notifications are enabled.");
        }
        Hub.MessageReceived += _wake.OnMessageReceived;
        if (config.DesktopNotifications)
        {
            Hub.ReviewPending += notifier!.Show;
        }

        _server = new LocalSocketServer(config.SocketPath, new RequestHandler(config, _store, Hub, files, _wake), log);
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
    public void Dispose()
    {
        _wake.Dispose();
        _store.Dispose();
        _icon?.Dispose();
    }

    /// <summary>
    /// Returns the notification area icon if the configuration selects it, or <see langword="null"/> to use Windows PowerShell.
    /// </summary>
    /// <remarks>
    /// The icon requires a shell in the session of the daemon. Without one, for example in a scheduled task that runs whether the
    /// user is logged on or not, the daemon falls back to Windows PowerShell.
    /// </remarks>
    private static NotifyIcon? CreateIcon(DaemonConfig config, DaemonLog log)
    {
        if (config.WindowsNotifier != WindowsNotifier.NotifyIcon || !OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            var icon = new NotifyIcon($"{DesktopNotifier.Title} ({config.MachineId})");
            log.Info("Desktop notifications use the notification area icon.");
            return icon;
        }
        catch (Win32Exception ex)
        {
            log.Warn($"Could not create the notification area icon, so desktop notifications use Windows PowerShell: {ex.Message}");
            return null;
        }
    }
}

using System.Net.Sockets;

using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Local;
using AgentMailbox.Protocol.Serialization;
using AgentMailbox.Protocol.Transport;

namespace AgentMailbox.Daemon.LocalServer;

/// <summary>
/// Accepts CLI connections on a Unix domain socket.
/// </summary>
/// <remarks>
/// The socket file has mode 0600 and its directory mode 0700, therefore only the system user of the
/// daemon can connect. Agents on the machine run as that user and are trusted, see <c>docs/Design.md</c> section 4.
/// </remarks>
internal sealed class LocalSocketServer
{
    private readonly string _path;
    private readonly RequestHandler _handler;
    private readonly DaemonLog _log;

    /// <summary>
    /// Initializes a server for the socket at <paramref name="path"/>.
    /// </summary>
    public LocalSocketServer(string path, RequestHandler handler, DaemonLog log)
    {
        _path = path;
        _handler = handler;
        _log = log;
    }

    /// <summary>
    /// Binds the socket. Call before <see cref="RunAsync"/>.
    /// </summary>
    /// <exception cref="IOException">Thrown if another daemon is listening on the socket.</exception>
    public Socket Bind()
    {
        string directory = Path.GetDirectoryName(_path) ?? ".";
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(directory);
        }
        else
        {
            Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        if (File.Exists(_path))
        {
            if (IsListening(_path))
            {
                throw new IOException($"Another daemon is listening on {_path}.");
            }

            // A socket file left by a daemon that did not shut down cleanly blocks bind.
            File.Delete(_path);
        }

        var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(_path));
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(_path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        listener.Listen(16);
        return listener;
    }

    /// <summary>
    /// Accepts connections on <paramref name="listener"/> until <paramref name="cancellationToken"/> is canceled, then removes the socket file.
    /// </summary>
    public async Task RunAsync(Socket listener, CancellationToken cancellationToken)
    {
        _log.Info($"Listening on {_path}");
        try
        {
            while (true)
            {
                Socket client = await listener.AcceptAsync(cancellationToken);
                _ = ServeAsync(client, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        finally
        {
            listener.Dispose();
            File.Delete(_path);
        }
    }

    private async Task ServeAsync(Socket client, CancellationToken cancellationToken)
    {
        await using var stream = new NetworkStream(client, ownsSocket: true);
        var channel = new JsonLineChannel(stream);
        try
        {
            while (await channel.ReadAsync(ProtocolJsonContext.Default.LocalRequest, cancellationToken) is LocalRequest request)
            {
                LocalResponse response = await _handler.HandleAsync(request, cancellationToken);
                await channel.WriteAsync(response, ProtocolJsonContext.Default.LocalResponse, cancellationToken);
            }
        }
        catch (InvalidDataException ex)
        {
            await TryWriteErrorAsync(channel, ex.Message, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException)
        {
            // The client disconnected or the daemon is stopping.
        }
        catch (Exception ex)
        {
            _log.Warn($"Local request failed: {ex}");
            await TryWriteErrorAsync(channel, "The daemon failed to handle the request.", cancellationToken, ErrorCodes.Internal);
        }
    }

    private static async Task TryWriteErrorAsync(JsonLineChannel channel, string detail, CancellationToken cancellationToken, string code = ErrorCodes.InvalidRequest)
    {
        try
        {
            await channel.WriteAsync<LocalResponse>(new ErrorResponse(code, detail), ProtocolJsonContext.Default.LocalResponse, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException)
        {
        }
    }

    private static bool IsListening(string path)
    {
        using var probe = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            probe.Connect(new UnixDomainSocketEndPoint(path));
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }
}

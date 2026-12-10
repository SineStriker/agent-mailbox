using System.Net.WebSockets;

using AgentMailbox.Protocol.Transport;

namespace AgentMailbox.Hub.Routing;

/// <summary>
/// Runs an authenticated session of any transport: registers it, replaces an older session of the same machine, and routes its frames until it ends.
/// </summary>
internal static class SessionHost
{
    /// <summary>
    /// Runs <paramref name="session"/> until the connection ends or <paramref name="cancellationToken"/> is canceled.
    /// </summary>
    /// <param name="services">The services of the hub.</param>
    /// <param name="session">The authenticated session.</param>
    /// <param name="transport">The name of the transport, for the log.</param>
    /// <param name="closeAsync">Closes the transport gracefully after the router returns.</param>
    /// <param name="cancellationToken">Ends the session.</param>
    public static async Task RunAsync(IServiceProvider services, HubSession session, string transport, Func<Task> closeAsync, CancellationToken cancellationToken)
    {
        ConnectionRegistry registry = services.GetRequiredService<ConnectionRegistry>();
        MessageRouter router = services.GetRequiredService<MessageRouter>();
        ILogger logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(SessionHost));

        HubSession? replaced = registry.Register(session);
        replaced?.Channel.Abort();
        logger.LogInformation("Machine {Machine} connected over {Transport}", session.MachineId, transport);
        try
        {
            await router.RunSessionAsync(session, cancellationToken);
            await closeAsync();
        }
        catch (Exception ex) when (ex is WebSocketException or FrameChannelException or OperationCanceledException)
        {
            logger.LogInformation("Machine {Machine} connection ended: {Reason}", session.MachineId, ex.Message);
        }
        finally
        {
            registry.Unregister(session);
            logger.LogInformation("Machine {Machine} disconnected", session.MachineId);
        }
    }
}

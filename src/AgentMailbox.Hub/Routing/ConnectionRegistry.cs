using System.Collections.Concurrent;

namespace AgentMailbox.Hub.Routing;

/// <summary>
/// Tracks the current session of each connected machine.
/// </summary>
/// <remarks>
/// A machine has at most one session. A new session of the same machine replaces the previous one,
/// because a daemon that reconnects after a network failure may leave a stale connection behind.
/// </remarks>
internal sealed class ConnectionRegistry
{
    private readonly ConcurrentDictionary<string, HubSession> _sessions = new();

    /// <summary>
    /// Registers <paramref name="session"/> as the current session of its machine.
    /// </summary>
    /// <returns>The replaced session, or <see langword="null"/>.</returns>
    public HubSession? Register(HubSession session)
    {
        HubSession? previous = null;
        _sessions.AddOrUpdate(
            session.MachineId,
            session,
            (_, existing) =>
            {
                previous = existing;
                return session;
            });
        return previous;
    }

    /// <summary>
    /// Removes <paramref name="session"/> if it is still the current session of its machine.
    /// </summary>
    public void Unregister(HubSession session) =>
        _sessions.TryRemove(new KeyValuePair<string, HubSession>(session.MachineId, session));

    /// <summary>
    /// Returns the current session of <paramref name="machineId"/>, or <see langword="null"/> if the machine is offline.
    /// </summary>
    public HubSession? Find(string machineId) => _sessions.GetValueOrDefault(machineId);

    /// <summary>
    /// Returns a snapshot of the registered sessions.
    /// </summary>
    public IReadOnlyList<HubSession> Sessions() => [.. _sessions.Values];

    /// <summary>
    /// Aborts every session.
    /// </summary>
    /// <remarks>
    /// The hub calls this method when it stops. Without it, the graceful shutdown of Kestrel waits for
    /// every open connection until the shutdown timeout expires. The daemons reconnect after the hub restarts.
    /// </remarks>
    public void AbortAll()
    {
        foreach (HubSession session in _sessions.Values)
        {
            session.Channel.Abort();
        }
    }
}

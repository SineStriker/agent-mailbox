using AgentMailbox.Daemon;
using AgentMailbox.Daemon.Configuration;

namespace AgentMailbox.IntegrationTests;

/// <summary>
/// A daemon running inside the test process.
/// </summary>
/// <param name="Config">The configuration of the daemon.</param>
/// <param name="Host">The running host.</param>
/// <param name="Stop">Cancels the host.</param>
/// <param name="Run">The task of the running host.</param>
internal sealed record RunningDaemon(DaemonConfig Config, DaemonHost Host, CancellationTokenSource Stop, Task Run) : IAsyncDisposable
{
    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await Stop.CancelAsync();
        await Run;
        Host.Dispose();
        Stop.Dispose();
    }
}

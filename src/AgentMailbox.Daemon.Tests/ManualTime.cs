namespace AgentMailbox.Daemon.Tests;

/// <summary>
/// A time provider whose current time changes only when a test advances it.
/// </summary>
internal sealed class ManualTime : TimeProvider
{
    private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}

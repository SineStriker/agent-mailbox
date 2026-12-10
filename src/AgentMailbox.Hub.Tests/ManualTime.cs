namespace AgentMailbox.Hub.Tests;

/// <summary>
/// A clock that moves only when a test advances it.
/// </summary>
internal sealed class ManualTime : TimeProvider
{
    private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <inheritdoc />
    public override DateTimeOffset GetUtcNow() => _now;

    /// <summary>
    /// Moves the clock forward by <paramref name="delta"/>.
    /// </summary>
    public void Advance(TimeSpan delta) => _now += delta;
}

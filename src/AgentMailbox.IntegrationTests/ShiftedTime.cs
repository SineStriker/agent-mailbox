namespace AgentMailbox.IntegrationTests;

/// <summary>
/// A clock that runs with the system clock, shifted by an offset that a test can increase. Timers run in real time.
/// </summary>
internal sealed class ShiftedTime : TimeProvider
{
    /// <summary>
    /// The offset added to the system time.
    /// </summary>
    public TimeSpan Offset { get; set; }

    /// <inheritdoc />
    public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + Offset;
}

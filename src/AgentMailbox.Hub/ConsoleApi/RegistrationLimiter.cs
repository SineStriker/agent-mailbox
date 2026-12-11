namespace AgentMailbox.Hub.ConsoleApi;

/// <summary>
/// Limits the registrations that the hub accepts in a sliding minute, because every registration computes a password hash.
/// </summary>
/// <remarks>
/// The limit applies to the whole hub rather than to a client address, because the hub may be behind a
/// reverse proxy and trusts no forwarded header. See <c>docs/Review.md</c> section 8.1.
/// </remarks>
internal sealed class RegistrationLimiter
{
    /// <summary>
    /// The registrations accepted in <see cref="Window"/>.
    /// </summary>
    public const int Limit = 10;

    /// <summary>
    /// The length of the sliding window.
    /// </summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    private readonly Lock _lock = new();
    private readonly Queue<DateTimeOffset> _accepted = new();
    private readonly TimeProvider _time;

    /// <summary>
    /// Initializes a limiter that reads the time from <paramref name="time"/>.
    /// </summary>
    public RegistrationLimiter(TimeProvider time)
    {
        _time = time;
    }

    /// <summary>
    /// Counts a registration attempt.
    /// </summary>
    /// <returns>Whether the attempt is within the limit.</returns>
    public bool TryAcquire()
    {
        lock (_lock)
        {
            DateTimeOffset now = _time.GetUtcNow();
            while (_accepted.TryPeek(out DateTimeOffset oldest) && now - oldest >= Window)
            {
                _accepted.Dequeue();
            }

            if (_accepted.Count >= Limit)
            {
                return false;
            }

            _accepted.Enqueue(now);
            return true;
        }
    }
}

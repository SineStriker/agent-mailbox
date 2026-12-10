namespace AgentMailbox.Daemon.Files;

/// <summary>
/// Limits the number of file requests of each machine in a sliding window of one minute.
/// </summary>
internal sealed class RequestRateLimiter
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    private readonly int _limit;
    private readonly TimeProvider _time;
    private readonly Dictionary<string, Queue<DateTimeOffset>> _requests = new(StringComparer.Ordinal);
    private readonly Lock _lock = new();

    /// <summary>
    /// Initializes a limiter that admits <paramref name="limit"/> requests per machine and minute.
    /// </summary>
    public RequestRateLimiter(int limit, TimeProvider time)
    {
        _limit = limit;
        _time = time;
    }

    /// <summary>
    /// Records a request of <paramref name="machine"/> and returns whether it is admitted.
    /// </summary>
    /// <remarks>
    /// A rejected request is not recorded, therefore a machine that exceeds the limit regains access
    /// one minute after its earliest admitted request.
    /// </remarks>
    public bool TryAcquire(string machine)
    {
        DateTimeOffset now = _time.GetUtcNow();
        lock (_lock)
        {
            if (!_requests.TryGetValue(machine, out Queue<DateTimeOffset>? times))
            {
                times = new Queue<DateTimeOffset>();
                _requests.Add(machine, times);
            }

            while (times.Count > 0 && now - times.Peek() >= Window)
            {
                times.Dequeue();
            }

            if (times.Count >= _limit)
            {
                return false;
            }

            times.Enqueue(now);
            return true;
        }
    }
}

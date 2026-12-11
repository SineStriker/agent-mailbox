namespace AgentMailbox.Hub.Storage;

/// <summary>
/// Removes the records older than the retention settings at startup and every 6 hours, see <c>docs/Review.md</c> section 8.4.
/// </summary>
internal sealed class RetentionService : BackgroundService
{
    /// <summary>
    /// The interval between two cleanups.
    /// </summary>
    public static readonly TimeSpan Interval = TimeSpan.FromHours(6);

    private readonly HubStore _store;
    private readonly TimeProvider _time;
    private readonly ILogger<RetentionService> _logger;

    public RetentionService(HubStore store, TimeProvider time, ILogger<RetentionService> logger)
    {
        _store = store;
        _time = time;
        _logger = logger;
    }

    /// <summary>
    /// Removes the records older than the retention settings at <paramref name="now"/>.
    /// </summary>
    /// <returns>The numbers of removed records.</returns>
    public static CleanupCounts Apply(HubStore store, DateTimeOffset now)
    {
        DataSummary summary = store.Summarize();
        CleanupCounts messages = summary.MessageRetentionDays is int messageDays
            ? store.RemoveBefore(now.AddDays(-messageDays), messages: true, audit: false)
            : new CleanupCounts(0, 0, 0);
        CleanupCounts audit = summary.AuditRetentionDays is int auditDays
            ? store.RemoveBefore(now.AddDays(-auditDays), messages: false, audit: true)
            : new CleanupCounts(0, 0, 0);
        return new CleanupCounts(messages.Messages, audit.AuditRecords, audit.FileWrites);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, _time);
        do
        {
            try
            {
                CleanupCounts removed = Apply(_store, _time.GetUtcNow());
                if (removed.Messages + removed.AuditRecords + removed.FileWrites > 0)
                {
                    _logger.LogInformation(
                        "hub removed {Messages} message(s), {Audit} audit record(s) and {Writes} write(s) by the retention settings",
                        removed.Messages, removed.AuditRecords, removed.FileWrites);
                }
            }
            catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
            {
                _logger.LogWarning(ex, "The retention cleanup failed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

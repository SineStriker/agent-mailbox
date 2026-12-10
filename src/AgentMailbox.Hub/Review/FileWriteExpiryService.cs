namespace AgentMailbox.Hub.Review;

/// <summary>
/// Discards approved file writes whose target stays offline, see <see cref="FileReviewService.Expiry"/>.
/// </summary>
internal sealed class FileWriteExpiryService : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    private readonly FileReviewService _reviews;
    private readonly TimeProvider _time;

    public FileWriteExpiryService(FileReviewService reviews, TimeProvider time)
    {
        _reviews = reviews;
        _time = time;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, _time);
        do
        {
            await _reviews.ExpireStaleAsync();
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

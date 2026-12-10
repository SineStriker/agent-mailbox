using AgentMailbox.Daemon.Files;

namespace AgentMailbox.Daemon.Tests.Files;

public sealed class RequestRateLimiterTests
{
    [Fact]
    public void TryAcquire_OverLimit_RejectsUntilWindowPasses()
    {
        var time = new ManualTime();
        var limiter = new RequestRateLimiter(2, time);
        Assert.True(limiter.TryAcquire("ws1"));
        time.Advance(TimeSpan.FromSeconds(30));
        Assert.True(limiter.TryAcquire("ws1"));
        Assert.False(limiter.TryAcquire("ws1"));

        time.Advance(TimeSpan.FromSeconds(30));
        Assert.True(limiter.TryAcquire("ws1"));
        Assert.False(limiter.TryAcquire("ws1"));
    }

    [Fact]
    public void TryAcquire_CountsMachinesSeparately()
    {
        var limiter = new RequestRateLimiter(1, new ManualTime());
        Assert.True(limiter.TryAcquire("ws1"));
        Assert.True(limiter.TryAcquire("gpu2"));
        Assert.False(limiter.TryAcquire("ws1"));
    }
}

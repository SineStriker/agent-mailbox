using AgentMailbox.Hub.ConsoleApi;

namespace AgentMailbox.Hub.Tests.ConsoleApi;

public sealed class RegistrationLimiterTests
{
    [Fact]
    public void TryAcquire_BeyondLimit_IsRejectedUntilWindowPasses()
    {
        var time = new ManualTime();
        var limiter = new RegistrationLimiter(time);

        for (int i = 0; i < RegistrationLimiter.Limit; i++)
        {
            Assert.True(limiter.TryAcquire());
        }

        Assert.False(limiter.TryAcquire());
        time.Advance(RegistrationLimiter.Window - TimeSpan.FromSeconds(1));
        Assert.False(limiter.TryAcquire());
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.True(limiter.TryAcquire());
    }

    [Fact]
    public void TryAcquire_RejectedAttempt_IsNotCounted()
    {
        var time = new ManualTime();
        var limiter = new RegistrationLimiter(time);
        for (int i = 0; i < RegistrationLimiter.Limit; i++)
        {
            Assert.True(limiter.TryAcquire());
        }

        // Rejected attempts during the window do not extend it.
        time.Advance(TimeSpan.FromSeconds(30));
        Assert.False(limiter.TryAcquire());
        time.Advance(TimeSpan.FromSeconds(30));

        Assert.True(limiter.TryAcquire());
    }
}

using FileGuard.Core.Pipeline;
using FileGuard.Core.Settings;

namespace FileGuard.UnitTests.Pipeline;

public class RetryPolicyTests
{
    private static RetryPolicy PolicyWith(int attempts, double delaySeconds, double maxSeconds) => new(new FileGuardSettings
    {
        Pipeline = new PipelineSettings
        {
            MaxReadAttempts = attempts,
            RetryDelay = TimeSpan.FromSeconds(delaySeconds),
            MaxRetryDelay = TimeSpan.FromSeconds(maxSeconds),
        },
    });

    [Fact]
    public void DelayDoublesAfterEachFailedAttempt()
    {
        var policy = PolicyWith(attempts: 10, delaySeconds: 1, maxSeconds: 100);

        Assert.Equal(TimeSpan.FromSeconds(1), policy.NextDelay(1));
        Assert.Equal(TimeSpan.FromSeconds(2), policy.NextDelay(2));
        Assert.Equal(TimeSpan.FromSeconds(4), policy.NextDelay(3));
        Assert.Equal(TimeSpan.FromSeconds(8), policy.NextDelay(4));
    }

    [Fact]
    public void DelayNeverExceedsTheMaximum()
    {
        var policy = PolicyWith(attempts: 50, delaySeconds: 1, maxSeconds: 10);

        Assert.Equal(TimeSpan.FromSeconds(10), policy.NextDelay(5));
        Assert.Equal(TimeSpan.FromSeconds(10), policy.NextDelay(49));
    }

    [Fact]
    public void GivesUpWhenTheAllowedAttemptsAreUsed()
    {
        var policy = PolicyWith(attempts: 3, delaySeconds: 1, maxSeconds: 10);

        Assert.NotNull(policy.NextDelay(2));
        Assert.Null(policy.NextDelay(3));
        Assert.Null(policy.NextDelay(4));
    }

    [Fact]
    public void OneAllowedAttemptMeansNoRetry()
    {
        var policy = PolicyWith(attempts: 1, delaySeconds: 1, maxSeconds: 10);

        Assert.Null(policy.NextDelay(1));
    }
}

using FileGuard.Core.Settings;

namespace FileGuard.Core.Pipeline;

/// <summary>
/// The rule for "this file is locked, should we try again, and when?". FileChangeAnalyzer asks it after every failed read.
/// It is pure arithmetic with no clock and no waiting of its own, so it can be tested instantly:
/// the wait doubles after each failed attempt (1 s, 2 s, 4 s ... by default) up to a ceiling, and after the allowed number of attempts it says "give up".
/// A file that is given up on is not forgotten: the next reconciliation scan looks at it again.
/// </summary>
public sealed class RetryPolicy(FileGuardSettings settings)
{
    /// <summary>
    /// Returns how long to wait before the next attempt, or null when no attempts are left.
    /// </summary>
    /// <param name="attemptsMade">How many reads of this file have already failed (1 after the first failure).</param>
    public TimeSpan? NextDelay(int attemptsMade)
    {
        var pipeline = settings.Pipeline;
        if (attemptsMade >= pipeline.MaxReadAttempts)
        {
            return null;
        }

        var doublings = Math.Clamp(attemptsMade - 1, 0, 30);
        var delay = pipeline.RetryDelay * Math.Pow(2, doublings);
        return delay < pipeline.MaxRetryDelay ? delay : pipeline.MaxRetryDelay;
    }
}

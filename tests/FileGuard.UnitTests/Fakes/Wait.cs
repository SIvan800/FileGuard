namespace FileGuard.UnitTests.Fakes;

/// <summary>
/// Helpers for tests of code that runs in the background: instead of sleeping for a guessed time,
/// the test waits until the expected thing has happened, and fails only if it has not happened within a generous limit.
/// </summary>
public static class Wait
{
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

    public static async Task UntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + Limit;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("The expected condition was not reached in time.");
            }

            await Task.Delay(10);
        }
    }

    /// <summary>
    /// Asserts that a task is still waiting after a short moment, i.e. that nothing it waits for has happened.
    /// </summary>
    public static async Task AssertStillWaitingAsync(Task task)
    {
        await Task.Delay(100);
        Assert.False(task.IsCompleted, "The operation finished although nothing should have released it.");
    }
}

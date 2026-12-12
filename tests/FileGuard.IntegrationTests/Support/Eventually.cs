namespace FileGuard.IntegrationTests.Support;

/// <summary>
/// A test helper for things that happen in the background (file system notifications, scans, retries). The operating system gives
/// no promise about when, or how many times, it reports a change, so a test must not sleep for a guessed time or count events exactly.
/// Instead it waits until the expected thing has happened, and fails only if that does not happen within a generous limit.
/// </summary>
public static class Eventually
{
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(15);

    public static async Task TrueAsync(Func<bool> condition, string because)
    {
        var deadline = DateTime.UtcNow + Limit;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"Waited {Limit.TotalSeconds:0} s but this never happened: {because}");
            }

            await Task.Delay(20);
        }
    }

    /// <summary>
    /// Asserts that something does NOT happen during the given time. Used for "nothing should be reported" checks.
    /// </summary>
    public static async Task StaysFalseAsync(Func<bool> condition, TimeSpan duration, string because)
    {
        var until = DateTime.UtcNow + duration;
        while (DateTime.UtcNow < until)
        {
            Assert.False(condition(), because);
            await Task.Delay(20);
        }
    }
}

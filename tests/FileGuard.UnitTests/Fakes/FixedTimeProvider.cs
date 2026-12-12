namespace FileGuard.UnitTests.Fakes;

/// <summary>
/// A stand-in for the system clock that always shows the same moment, so tests can check timestamps exactly.
/// </summary>
public sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

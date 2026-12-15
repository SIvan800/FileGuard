using FileGuard.Core.Detection;
using FileGuard.Core.Models;
using static FileGuard.Core.Models.FileSystemEventType;

namespace FileGuard.UnitTests.Detection;

public class SlidingWindowTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);

    private readonly SlidingWindow _window = new(TimeSpan.FromSeconds(10));

    private static DateTimeOffset At(double seconds) => Start.AddSeconds(seconds);

    [Fact]
    public void EmptyWindow_HasNothing()
    {
        Assert.Equal(0, _window.DistinctFiles);
        Assert.Equal(0, _window.RawEvents);
        Assert.Empty(_window.SamplePaths(10));
    }

    [Fact]
    public void EachFileCountsOnce_NoMatterHowManyEvents()
    {
        _window.Add(Changed, @"C:\a.txt", At(0));
        _window.Add(Changed, @"C:\a.txt", At(1));
        _window.Add(Changed, @"C:\a.txt", At(2));

        Assert.Equal(1, _window.DistinctFiles);
        Assert.Equal(1, _window.FilesWith(Changed));
        Assert.Equal(3, _window.RawEvents);
        Assert.Equal(3, _window.RawEventsOf(Changed));
    }

    [Fact]
    public void NewTypeOnAKnownFile_RaisesThatTypesCount_ButNotTheNumberOfFiles()
    {
        _window.Add(Created, @"C:\a.txt", At(0));
        _window.Add(Changed, @"C:\a.txt", At(1));
        _window.Add(Renamed, @"C:\a.txt", At(2));

        Assert.Equal(1, _window.DistinctFiles);
        Assert.Equal(1, _window.FilesWith(Created));
        Assert.Equal(1, _window.FilesWith(Changed));
        Assert.Equal(1, _window.FilesWith(Renamed));
        Assert.Equal(0, _window.FilesWith(Deleted));
    }

    [Fact]
    public void DifferentFiles_AreCountedSeparately_PerType()
    {
        _window.Add(Changed, @"C:\a.txt", At(0));
        _window.Add(Changed, @"C:\b.txt", At(0));
        _window.Add(Deleted, @"C:\c.txt", At(0));

        Assert.Equal(3, _window.DistinctFiles);
        Assert.Equal(2, _window.FilesWith(Changed));
        Assert.Equal(1, _window.FilesWith(Deleted));
    }

    [Fact]
    public void FileWithTheSamePathInOtherCase_IsTheSameFile()
    {
        _window.Add(Changed, @"C:\Docs\A.txt", At(0));
        _window.Add(Changed, @"c:\docs\a.TXT", At(1));

        Assert.Equal(1, _window.DistinctFiles);
    }

    [Fact]
    public void FileLeavesTheWindowOneWindowLengthAfterItWasFirstSeen()
    {
        _window.Add(Changed, @"C:\a.txt", At(0));

        _window.Add(Changed, @"C:\b.txt", At(9.9));
        Assert.Equal(2, _window.DistinctFiles); // 9.9 s later: still inside

        _window.Add(Changed, @"C:\c.txt", At(10));
        Assert.Equal(2, _window.DistinctFiles); // exactly one length later: a.txt has left
        Assert.DoesNotContain(@"C:\a.txt", _window.SamplePaths(10));
    }

    [Fact]
    public void ActivityOnAKnownFile_DoesNotExtendItsStay()
    {
        _window.Add(Changed, @"C:\a.txt", At(0));
        _window.Add(Changed, @"C:\a.txt", At(8)); // touched again, but the entry still dates from second 0

        _window.Add(Changed, @"C:\b.txt", At(10.5));

        Assert.Equal(1, _window.DistinctFiles);
        Assert.Equal(@"C:\b.txt", Assert.Single(_window.SamplePaths(10)));
    }

    [Fact]
    public void TypeCountsFallWhenTheFileLeaves()
    {
        _window.Add(Created, @"C:\a.txt", At(0));
        _window.Add(Changed, @"C:\a.txt", At(1));
        _window.Add(Deleted, @"C:\b.txt", At(5));

        _window.Add(Changed, @"C:\c.txt", At(12));

        Assert.Equal(0, _window.FilesWith(Created));
        Assert.Equal(1, _window.FilesWith(Changed)); // only c.txt
        Assert.Equal(1, _window.FilesWith(Deleted)); // b.txt is still inside
    }

    [Fact]
    public void RawEventsLeaveTheWindowToo()
    {
        _window.Add(Changed, @"C:\a.txt", At(0));
        _window.Add(Changed, @"C:\a.txt", At(6));
        _window.Add(Changed, @"C:\a.txt", At(11));

        Assert.Equal(2, _window.RawEvents); // the event at second 0 has left
        Assert.Equal(2, _window.RawEventsOf(Changed));
    }

    [Fact]
    public void QuietPeriod_EmptiesTheWindowOnTheNextEvent()
    {
        for (var i = 0; i < 20; i++)
        {
            _window.Add(Changed, $@"C:\{i}.txt", At(0));
        }

        _window.Add(Changed, @"C:\late.txt", At(3600));

        Assert.Equal(1, _window.DistinctFiles);
        Assert.Equal(1, _window.RawEvents);
    }

    [Fact]
    public void EventOlderThanTheWindow_IsIgnored()
    {
        _window.Add(Changed, @"C:\now.txt", At(100));

        _window.Add(Changed, @"C:\old.txt", At(50));

        Assert.Equal(1, _window.DistinctFiles);
        Assert.Equal(1, _window.RawEvents);
    }

    [Fact]
    public void SlightlyOutOfOrderEvents_AreCountedNormally()
    {
        _window.Add(Changed, @"C:\a.txt", At(5));
        _window.Add(Changed, @"C:\b.txt", At(4.9)); // arrived second, happened a moment earlier

        Assert.Equal(2, _window.DistinctFiles);
    }

    [Fact]
    public void SamplePaths_AreOldestFirst_AndLimited()
    {
        for (var i = 0; i < 10; i++)
        {
            _window.Add(Changed, $@"C:\{i}.txt", At(i * 0.1));
        }

        var sample = _window.SamplePaths(3);

        Assert.Equal([@"C:\0.txt", @"C:\1.txt", @"C:\2.txt"], sample);
    }

    [Fact]
    public void FilesByType_ListsAllFourTypes()
    {
        _window.Add(Changed, @"C:\a.txt", At(0));

        var counts = _window.FilesByType();

        Assert.Equal(4, counts.Count);
        Assert.Equal(1, counts[Changed]);
        Assert.Equal(0, counts[Created]);
    }
}

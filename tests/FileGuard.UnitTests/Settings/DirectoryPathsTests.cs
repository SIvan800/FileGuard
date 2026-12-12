using FileGuard.Core.Settings;

namespace FileGuard.UnitTests.Settings;

public class DirectoryPathsTests
{
    [Theory]
    [InlineData(@"C:\Data", @"C:\Data")]
    [InlineData(@"C:\Data\", @"C:\Data")]
    [InlineData(@"C:\Data\Sub\..", @"C:\Data")]
    [InlineData(@"C:\", @"C:\")]
    public void TryNormalize_AcceptsFullPaths_AndCleansThem(string input, string expected)
    {
        Assert.True(DirectoryPaths.TryNormalize(input, out var normalized));
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(@"Data")]
    [InlineData(@"..\Data")]
    [InlineData(@"\Data")]
    [InlineData(@"C:Data")]
    public void TryNormalize_RejectsEmptyAndRelativePaths(string? input)
    {
        Assert.False(DirectoryPaths.TryNormalize(input, out _));
    }

    [Theory]
    [InlineData(@"C:\Data", @"c:\DATA\")]
    [InlineData(@"C:\Data\Sub\..", @"C:\Data")]
    public void AreSame_IgnoresCaseTrailingSeparatorAndDotSegments(string first, string second)
    {
        Assert.True(DirectoryPaths.AreSame(first, second));
    }

    [Fact]
    public void AreSame_DifferentDirectories_IsFalse()
    {
        Assert.False(DirectoryPaths.AreSame(@"C:\Data", @"C:\Data2"));
    }

    [Theory]
    [InlineData(@"C:\Data\Sub", @"C:\Data")]
    [InlineData(@"C:\Data\Sub\Deeper\file.txt", @"c:\data\")]
    [InlineData(@"C:\Data", @"C:\")]
    public void IsInside_PathBelowDirectory_IsTrue(string path, string directory)
    {
        Assert.True(DirectoryPaths.IsInside(path, directory));
    }

    [Theory]
    [InlineData(@"C:\Data", @"C:\Data")]
    [InlineData(@"C:\Data2", @"C:\Data")]
    [InlineData(@"C:\Data2\Sub", @"C:\Data")]
    [InlineData(@"D:\Data\Sub", @"C:\Data")]
    [InlineData(@"C:\Data", @"C:\Data\Sub")]
    public void IsInside_SameOtherOrSimilarlyNamedDirectory_IsFalse(string path, string directory)
    {
        Assert.False(DirectoryPaths.IsInside(path, directory));
    }

    [Fact]
    public void SameSet_IgnoresOrderCaseAndTrailingSeparator()
    {
        Assert.True(DirectoryPaths.SameSet([@"C:\A", @"C:\B\"], [@"c:\b", @"C:\a\"]));
    }

    [Fact]
    public void SameSet_DifferentDirectories_IsFalse()
    {
        Assert.False(DirectoryPaths.SameSet([@"C:\A"], [@"C:\A", @"C:\B"]));
        Assert.False(DirectoryPaths.SameSet([@"C:\A"], [@"C:\B"]));
    }
}

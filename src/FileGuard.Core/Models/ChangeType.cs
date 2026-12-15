namespace FileGuard.Core.Models;

/// <summary>
/// The types of verified difference between what FileGuard knew about a file and what is on disk now.
/// </summary>
public enum ChangeType
{
    Created,
    Modified,
    Deleted,
    Renamed,
}

namespace FileGuard.Core.Models;

/// <summary>
/// The kinds of verified difference between what FileGuard knew about a file and what is on disk now.
/// </summary>
public enum ChangeKind
{
    Created,
    Modified,
    Deleted,
    Renamed,
}

using FileGuard.Core.Settings;

namespace FileGuard.Core.Interfaces;

/// <summary>
/// The contract for "can FileGuard really use the configured directories?".
/// Core states what it needs; Infrastructure fulfils it by trying real operations on the disk (DirectoryPermissionsValidator).
/// StartupRunner depends only on this contract, so the startup sequence can be tested without touching a real disk.
/// </summary>
public interface IDirectoryPermissionsValidator
{
    /// <summary>
    /// Checks every monitored directory and the baseline directory, and returns one message per problem found.
    /// An empty list means all the directories can be used.
    /// </summary>
    IReadOnlyList<string> Validate(FileGuardSettings settings);
}

namespace FileGuard.Core.Models;

/// <summary>
/// The two rules by which SuffixDetector reports a file name's suffix. A signal records the rules that matched;
/// both can match the same change.
/// </summary>
[Flags]
public enum SuffixRules
{
    /// <summary>
    /// The suffix of a created or renamed file is on the configured list of suspicious suffixes.
    /// </summary>
    OnSuspiciousList = 1,

    /// <summary>
    /// A known (baselined) file was renamed and its suffix is not the one it had.
    /// </summary>
    ChangedOnRename = 2,
}

using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

[assembly: SupportedOSPlatform("windows")]

namespace FileGuard.IntegrationTests.Support;

/// <summary>
/// A test helper that makes Windows refuse some rights on a directory or a file, so tests can see how FileGuard
/// behaves when access is denied, which is the situation it will meet on a real user's machine.
/// The refusal lasts until the object is disposed, which restores the original permissions.
/// </summary>
public sealed class DeniedAccess : IDisposable
{
    private readonly Action _restore;

    private DeniedAccess(Action restore) => _restore = restore;

    public static DeniedAccess ToDirectory(string directory, FileSystemRights rights)
    {
        var info = new DirectoryInfo(directory);
        var rule = DenyRule(rights);

        var security = info.GetAccessControl();
        security.AddAccessRule(rule);
        info.SetAccessControl(security);

        return new DeniedAccess(() =>
        {
            var current = info.GetAccessControl();
            current.RemoveAccessRule(rule);
            info.SetAccessControl(current);
        });
    }

    public static DeniedAccess ToFile(string file, FileSystemRights rights)
    {
        var info = new FileInfo(file);
        var rule = DenyRule(rights);

        var security = info.GetAccessControl();
        security.AddAccessRule(rule);
        info.SetAccessControl(security);

        return new DeniedAccess(() =>
        {
            var current = info.GetAccessControl();
            current.RemoveAccessRule(rule);
            info.SetAccessControl(current);
        });
    }

    public void Dispose() => _restore();

    private static FileSystemAccessRule DenyRule(FileSystemRights rights) =>
        new(WindowsIdentity.GetCurrent().User!, rights, AccessControlType.Deny);
}

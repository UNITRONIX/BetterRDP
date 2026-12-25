using System.Security.AccessControl;
using System.Security.Principal;

namespace BetterRDP.WindowsHost.Connector;

/// <summary>
/// Restricts %ProgramData%\BetterRDP to SYSTEM and Administrators with
/// inheritance disabled, so connector state is not readable by standard users.
/// </summary>
public static class ConnectorDataAcl
{
    private static readonly SecurityIdentifier LocalSystem = new(WellKnownSidType.LocalSystemSid, null);
    private static readonly SecurityIdentifier Administrators = new(WellKnownSidType.BuiltinAdministratorsSid, null);

    public static void EnsureDirectory(string directoryPath)
    {
        Directory.CreateDirectory(directoryPath);
        var existingFiles = Directory.EnumerateFiles(directoryPath).ToArray();
        foreach (var file in existingFiles)
            EnsureFile(file);

        var directory = new DirectoryInfo(directoryPath);
        var security = directory.GetAccessControl();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.SetAccessRule(new FileSystemAccessRule(LocalSystem, FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None, AccessControlType.Allow));
        security.SetAccessRule(new FileSystemAccessRule(Administrators, FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None, AccessControlType.Allow));
        directory.SetAccessControl(security);
    }

    public static void EnsureFile(string filePath)
    {
        if (!File.Exists(filePath)) return;
        var file = new FileInfo(filePath);
        var security = file.GetAccessControl();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.SetAccessRule(new FileSystemAccessRule(LocalSystem, FileSystemRights.FullControl,
            InheritanceFlags.None, PropagationFlags.None, AccessControlType.Allow));
        security.SetAccessRule(new FileSystemAccessRule(Administrators, FileSystemRights.FullControl,
            InheritanceFlags.None, PropagationFlags.None, AccessControlType.Allow));
        file.SetAccessControl(security);
    }
}

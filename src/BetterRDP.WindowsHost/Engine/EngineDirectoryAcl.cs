using System.Security.AccessControl;
using System.Security.Principal;

namespace BetterRDP.WindowsHost.Engine;

/// <summary>
/// Grants the TermService host account read/execute on the engine folder so ServiceDll can load,
/// and lets that account create the engine log and apply-result files.
/// TermService runs as NetworkService (<c>svchost.exe -k NetworkService</c>). LocalService is kept
/// for older host configurations.
/// </summary>
public static class EngineDirectoryAcl
{
    public static void Apply(string directory)
    {
        Directory.CreateDirectory(directory);
        var inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        var dirInfo = new DirectoryInfo(directory);
        var security = dirInfo.GetAccessControl();
        Grant(security, WellKnownSidType.BuiltinAdministratorsSid, FileSystemRights.FullControl, inherit);
        Grant(security, WellKnownSidType.LocalSystemSid, FileSystemRights.FullControl, inherit);
        Grant(security, WellKnownSidType.LocalServiceSid, FileSystemRights.ReadAndExecute, inherit);
        Grant(security, WellKnownSidType.NetworkServiceSid, FileSystemRights.ReadAndExecute, inherit);
        // CreateFiles applies to the directory itself. Object-inherit of write bits would make
        // NetworkService able to modify the DLL.
        Grant(security, WellKnownSidType.NetworkServiceSid, FileSystemRights.CreateFiles, InheritanceFlags.None);
        dirInfo.SetAccessControl(security);

        // Create writable placeholders first so NetworkService gets Modify on them before the
        // native wrapper (running as NetworkService) creates them itself.
        foreach (var name in new[] { EngineLayout.LogFileName, EngineLayout.ApplyFileName })
        {
            var path = Path.Combine(directory, name);
            if (!File.Exists(path))
            {
                using var placeholder = File.Create(path);
            }
        }

        foreach (var file in Directory.EnumerateFiles(directory))
        {
            var info = new FileInfo(file);
            var fileSecurity = info.GetAccessControl();
            Grant(fileSecurity, WellKnownSidType.BuiltinAdministratorsSid, FileSystemRights.FullControl, InheritanceFlags.None);
            Grant(fileSecurity, WellKnownSidType.LocalSystemSid, FileSystemRights.FullControl, InheritanceFlags.None);
            Grant(fileSecurity, WellKnownSidType.LocalServiceSid, FileSystemRights.ReadAndExecute, InheritanceFlags.None);
            var serviceRights = FileSystemRights.ReadAndExecute;
            if (IsServiceWritableName(info.Name))
            {
                serviceRights |= FileSystemRights.Modify;
            }

            Grant(fileSecurity, WellKnownSidType.NetworkServiceSid, serviceRights, InheritanceFlags.None);
            info.SetAccessControl(fileSecurity);
        }
    }

    /// <summary>True when the directory and its log/apply files already carry the service ACLs.</summary>
    public static bool IsApplied(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return false;
        }

        var networkService = new SecurityIdentifier(WellKnownSidType.NetworkServiceSid, null);
        try
        {
            var dirSecurity = new DirectoryInfo(directory).GetAccessControl();
            var dirRules = dirSecurity.GetAccessRules(true, true, typeof(SecurityIdentifier))
                .Cast<FileSystemAccessRule>()
                .ToArray();
            if (!dirRules.Any(rule =>
                    rule.IdentityReference.Equals(networkService)
                    && rule.AccessControlType == AccessControlType.Allow
                    && rule.FileSystemRights.HasFlag(FileSystemRights.CreateFiles)
                    && rule.InheritanceFlags == InheritanceFlags.None))
            {
                return false;
            }

            foreach (var name in new[] { EngineLayout.LogFileName, EngineLayout.ApplyFileName })
            {
                var path = Path.Combine(directory, name);
                if (!File.Exists(path))
                {
                    return false;
                }

                var fileRules = new FileInfo(path).GetAccessControl()
                    .GetAccessRules(true, true, typeof(SecurityIdentifier))
                    .Cast<FileSystemAccessRule>()
                    .ToArray();
                if (!fileRules.Any(rule =>
                        rule.IdentityReference.Equals(networkService)
                        && rule.AccessControlType == AccessControlType.Allow
                        && rule.FileSystemRights.HasFlag(FileSystemRights.Modify)))
                {
                    return false;
                }
            }

            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    internal static bool IsServiceWritableName(string fileName)
        => string.Equals(fileName, EngineLayout.LogFileName, StringComparison.OrdinalIgnoreCase)
           || string.Equals(fileName, EngineLayout.ApplyFileName, StringComparison.OrdinalIgnoreCase);

    private static void Grant(
        FileSystemSecurity security,
        WellKnownSidType sid,
        FileSystemRights rights,
        InheritanceFlags inherit)
    {
        security.AddAccessRule(new FileSystemAccessRule(
            new SecurityIdentifier(sid, null),
            rights,
            inherit,
            PropagationFlags.None,
            AccessControlType.Allow));
    }
}

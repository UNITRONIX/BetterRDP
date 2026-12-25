using System.Security.AccessControl;
using System.Security.Principal;

namespace BetterRDP.WindowsHost.Storage;

/// <summary>
/// Machine-level locations under ProgramData. Anything the service needs before somebody logs on has
/// to live here: %LOCALAPPDATA% resolves to the profile of whichever account runs the process, so the
/// GUI and the service would silently read and write two different files.
/// </summary>
public static class ProgramDataLayout
{
    public const string ProductFolderName = "BetterRDP";

    public static string Root { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        ProductFolderName);

    /// <summary>The one policy both the GUI edits and the service enforces.</summary>
    public static string PolicyPath => Path.Combine(Root, "policy.json");

    public static string LogsDirectory => Path.Combine(Root, "logs");

    public static string StateDirectory => Path.Combine(Root, "state");

    /// <summary>Written by the service so the GUI can prove it is alive without a second IPC channel.</summary>
    public static string HeartbeatPath => Path.Combine(StateDirectory, "heartbeat.json");

    /// <summary>Fallback directory the native engine writes to when its module folder is not writable.</summary>
    public static string SessionEngineDirectory => Path.Combine(Root, "SessionEngine");

    public static string SessionEngineApplyPath
        => Path.Combine(SessionEngineDirectory, "BetterRDP.SessionEngine.apply");

    public static string SessionEngineLogPath
        => Path.Combine(SessionEngineDirectory, "BetterRDP.SessionEngine.log");

    /// <summary>
    /// Creates the tree and its access rules. Idempotent and best-effort: a Viewer-mode process cannot
    /// harden ACLs it does not own, and startup must not fail over a permissions detail.
    /// </summary>
    public static void Ensure()
    {
        TryApply(() =>
        {
            Directory.CreateDirectory(Root);
            Directory.CreateDirectory(LogsDirectory);
            Directory.CreateDirectory(StateDirectory);
        });

        // Each step is guarded on its own: a Viewer process that cannot rewrite an inherited ACL must
        // still leave the folders usable, and one failure must not skip the hardening of the others.
        TryApply(GrantOnRoot);
        TryApply(() => GrantPrivate(LogsDirectory));
        TryApply(GrantOnState);
    }

    /// <summary>
    /// True when this process can create the folder and write a file in it. Used to decide where logs
    /// belong; the policy never falls back, because two processes reading two files is the bug this
    /// layout exists to remove.
    /// </summary>
    public static bool CanWriteTo(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        try
        {
            Directory.CreateDirectory(directory);
            var probe = Path.Combine(directory, $".write-probe-{Environment.ProcessId}");
            File.WriteAllText(probe, string.Empty);
            File.Delete(probe);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void GrantOnRoot()
    {
        // Users may read the policy so a Viewer can show it, and traverse the folder to reach state.
        var info = new DirectoryInfo(Root);
        var security = info.GetAccessControl();
        Grant(security, WellKnownSidType.BuiltinAdministratorsSid, FileSystemRights.FullControl);
        Grant(security, WellKnownSidType.LocalSystemSid, FileSystemRights.FullControl);
        Grant(security, WellKnownSidType.BuiltinUsersSid, FileSystemRights.ReadAndExecute);
        info.SetAccessControl(security);
    }

    private static void GrantOnState()
    {
        var info = new DirectoryInfo(StateDirectory);
        var security = info.GetAccessControl();
        Grant(security, WellKnownSidType.BuiltinAdministratorsSid, FileSystemRights.FullControl);
        Grant(security, WellKnownSidType.LocalSystemSid, FileSystemRights.FullControl);
        Grant(security, WellKnownSidType.BuiltinUsersSid, FileSystemRights.ReadAndExecute);
        info.SetAccessControl(security);
    }

    private static void GrantPrivate(string directory)
    {
        // Session names and timings in the logs are not for ordinary users, so the inherited read
        // access is cut off here instead of pretending the file content stays private.
        var info = new DirectoryInfo(directory);
        var security = info.GetAccessControl();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        Grant(security, WellKnownSidType.BuiltinAdministratorsSid, FileSystemRights.FullControl);
        Grant(security, WellKnownSidType.LocalSystemSid, FileSystemRights.FullControl);
        info.SetAccessControl(security);
    }

    private static void Grant(FileSystemSecurity security, WellKnownSidType sid, FileSystemRights rights)
    {
        security.AddAccessRule(new FileSystemAccessRule(
            new SecurityIdentifier(sid, null),
            rights,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None,
            AccessControlType.Allow));
    }

    private static void TryApply(Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Callers detect the situation through CanWriteTo or a failed write of their own.
        }
    }
}

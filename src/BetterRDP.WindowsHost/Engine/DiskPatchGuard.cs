using BetterRDP.Core;

namespace BetterRDP.WindowsHost.Engine;

/// <summary>
/// Blocks any attempt to treat System32\termsrv.dll as a writable BetterRDP payload target.
/// BetterRDP may only patch termsrv in memory via the ServiceDll wrapper.
/// </summary>
public static class DiskPatchGuard
{
    public static void EnsureNotTermsrvOnDisk(string? path, string operation)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        string candidate;
        string termsrv;
        try
        {
            candidate = Path.GetFullPath(Environment.ExpandEnvironmentVariables(path.Trim().Trim('"')));
            termsrv = Path.GetFullPath(TermServiceDllConfig.DefaultTermsrvPath);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new HostOperationException(
                L.Format("engine.disk.badpath", ("operation", operation), ("detail", exception.Message)));
        }

        if (string.Equals(candidate, termsrv, StringComparison.OrdinalIgnoreCase))
        {
            throw new HostOperationException(
                L.Format("engine.disk.neverwrites", ("operation", operation)));
        }

        var fileName = Path.GetFileName(candidate);
        if (string.Equals(fileName, "termsrv.dll", StringComparison.OrdinalIgnoreCase)
            && IsUnderWindowsSystemDirectory(candidate))
        {
            throw new HostOperationException(
                L.Format("engine.disk.system", ("operation", operation)));
        }
    }

    public static bool IsUnderWindowsSystemDirectory(string fullPath)
    {
        var system = Path.GetFullPath(Environment.GetFolderPath(Environment.SpecialFolder.System));
        var windows = Path.GetFullPath(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        return fullPath.StartsWith(system + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || fullPath.StartsWith(system + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || string.Equals(fullPath, system, StringComparison.OrdinalIgnoreCase)
            || fullPath.StartsWith(Path.Combine(windows, "SysWOW64") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}

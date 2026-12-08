using BetterRDP.Core.Models;

namespace BetterRDP.WindowsHost.Engine;

/// <summary>
/// Removes known leftover RDP Wrapper files (warning-only) so Install can proceed without manual cleanup.
/// Never touches System32\termsrv.dll or stock ServiceDll.
/// </summary>
public static class ForeignWrapperCleanup
{
    public static IReadOnlyList<string> TryRemoveWarningLeftovers(EngineCollisionReport? report = null)
    {
        report ??= TermsrvCollisionScanner.Scan();
        var removed = new List<string>();

        foreach (var finding in report.Findings)
        {
            if (finding.Severity != EngineCollisionSeverity.Warning
                || !string.Equals(finding.Code, "leftover-rdpwrap", StringComparison.Ordinal))
            {
                continue;
            }

            // Message format: localized "Leftover RDP Wrapper: {path}".
            var path = ExtractPath(finding.Message);
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                continue;
            }

            if (!IsSafeLeftoverPath(path))
            {
                continue;
            }

            try
            {
                File.Delete(path);
                removed.Add(path);
                TryDeleteEmptyParent(path);
            }
            catch
            {
                // Best-effort; Install will still proceed if leftovers stay Warning-only.
            }
        }

        return removed;
    }

    internal static string? ExtractPath(string message)
    {
        // Keep the previous Polish prefix so existing callers still resolve a path
        // while catalogs supply the localized sentence.
        var prefixes = new[]
        {
            L.Get("engine.finding.leftoverprefix"),
            "Leftover RDP Wrapper: ",
            "Pozostałości RDP Wrapper: "
        };

        foreach (var prefix in prefixes.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (message.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return message[prefix.Length..].Trim();
            }
        }

        return null;
    }

    internal static bool IsSafeLeftoverPath(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            var name = Path.GetFileName(full);
            if (string.Equals(name, "termsrv.dll", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var system32 = Path.GetFullPath(
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), ""));
            if (full.StartsWith(system32, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void TryDeleteEmptyParent(string filePath)
    {
        try
        {
            var dir = Path.GetDirectoryName(filePath);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            {
                return;
            }

            if (!Directory.EnumerateFileSystemEntries(dir).Any())
            {
                Directory.Delete(dir, recursive: false);
            }
        }
        catch
        {
            // ignore
        }
    }
}

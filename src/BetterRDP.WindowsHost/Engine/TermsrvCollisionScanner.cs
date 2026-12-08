using System.Diagnostics;
using BetterRDP.Core.Models;

namespace BetterRDP.WindowsHost.Engine;

/// <summary>
/// Detects other RDP / termsrv wrappers and on-disk patches that collide with BetterRDP.
/// </summary>
public static class TermsrvCollisionScanner
{
    private static readonly string[] KnownForeignWrapperNames =
    [
        "rdpwrap.dll",
        "rdpwrap64.dll",
        "rdpwrapper.dll",
        "rdpwrapservice.dll"
    ];

    private static readonly string[] KnownLeftoverRelativeDirs =
    [
        Path.Combine("RDP Wrapper"),
        Path.Combine("RDPWrapper"),
        Path.Combine("rdpwrap")
    ];

    private static readonly string[] KnownLeftoverFileNames =
    [
        "rdpwrap.dll",
        "rdpwrap.ini",
        "rdpwrap64.dll",
        "RDPWInst.exe",
        "RDPConf.exe",
        "RDPCheck.exe"
    ];

    private static readonly string[] KnownTermsrvBackupNames =
    [
        "termsrv.dll.bak",
        "termsrv.dll.old",
        "termsrv.dll.backup",
        "termsrv.dll.original",
        "termsrv_original.dll",
        "termsrv.bak",
        "termsrv.dll~"
    ];

    public static EngineCollisionReport Scan(string? serviceDll = null, string? termsrvPath = null)
    {
        serviceDll ??= TermServiceDllConfig.ReadServiceDll();
        termsrvPath ??= TermServiceDllConfig.DefaultTermsrvPath;
        var findings = new List<EngineCollisionFinding>();

        ScanServiceDll(serviceDll, findings);
        ScanLeftoverInstalls(findings);
        ScanTermsrvOnDisk(termsrvPath, findings);

        return findings.Count == 0
            ? EngineCollisionReport.Empty
            : new EngineCollisionReport(findings);
    }

    /// <summary>Pure helper for unit tests — classify a ServiceDll path without touching the registry.</summary>
    internal static EngineCollisionFinding? ClassifyServiceDll(string? serviceDll)
    {
        if (string.IsNullOrWhiteSpace(serviceDll)
            || EngineLayout.IsOurServiceDll(serviceDll)
            || TermServiceDllConfig.IsStockTermsrv(serviceDll))
        {
            return null;
        }

        var expanded = Expand(serviceDll);
        var fileName = Path.GetFileName(expanded);
        var label = IdentifyWrapperLabel(fileName);
        var exists = File.Exists(expanded);
        var detail = exists
            ? expanded
            : L.Format("engine.finding.pathmissing", ("path", expanded));
        return new EngineCollisionFinding(
            "foreign-servicedll",
            L.Format("engine.finding.foreign", ("name", label), ("path", detail)),
            EngineCollisionSeverity.Blocking);
    }

    /// <summary>Pure helper for unit tests — leftover path probe results.</summary>
    internal static IEnumerable<EngineCollisionFinding> ClassifyLeftoverPaths(IEnumerable<string> candidateFiles)
    {
        foreach (var path in candidateFiles.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                continue;
            }

            yield return new EngineCollisionFinding(
                "leftover-rdpwrap",
                L.Format("engine.finding.leftover", ("path", path)),
                EngineCollisionSeverity.Warning);
        }
    }

    /// <summary>Pure helper for unit tests — interpret termsrv authenticity signals.</summary>
    internal static IEnumerable<EngineCollisionFinding> ClassifyTermsrvSignals(
        string termsrvPath,
        bool fileExists,
        string? companyName,
        bool trustVerified,
        IEnumerable<string> backupFilesPresent)
    {
        if (!fileExists)
        {
            yield return new EngineCollisionFinding(
                "termsrv-missing",
                L.Format("engine.finding.termsrvmissing", ("path", termsrvPath)),
                EngineCollisionSeverity.Blocking);
            yield break;
        }

        foreach (var backup in backupFilesPresent.Where(p => !string.IsNullOrWhiteSpace(p)))
        {
            yield return new EngineCollisionFinding(
                "termsrv-backup",
                L.Format("engine.finding.termsrvbackup", ("path", backup)),
                EngineCollisionSeverity.Blocking);
        }

        if (!trustVerified)
        {
            var company = companyName?.Trim() ?? "";
            if (string.IsNullOrEmpty(company) || !company.Contains("Microsoft", StringComparison.OrdinalIgnoreCase))
            {
                yield return new EngineCollisionFinding(
                    "termsrv-untrusted",
                    string.IsNullOrEmpty(company)
                        ? L.Get("engine.finding.termsrvuntrusted")
                        : L.Format("engine.finding.termsrvcompany", ("name", Truncate(company, 60))),
                    EngineCollisionSeverity.Blocking);
            }
            else
            {
                // Catalog-signed system files sometimes fail embedded checks; CompanyName OK → soft warn only.
                yield return new EngineCollisionFinding(
                    "termsrv-trust-uncertain",
                    L.Get("engine.finding.termsrvuncertain"),
                    EngineCollisionSeverity.Warning);
            }
        }
    }

    private static void ScanServiceDll(string? serviceDll, List<EngineCollisionFinding> findings)
    {
        var finding = ClassifyServiceDll(serviceDll);
        if (finding is not null)
        {
            findings.Add(finding);
        }
    }

    private static void ScanLeftoverInstalls(List<EngineCollisionFinding> findings)
    {
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)
        };

        var candidates = new List<string>();
        foreach (var root in roots.Where(r => !string.IsNullOrWhiteSpace(r)))
        {
            foreach (var relative in KnownLeftoverRelativeDirs)
            {
                var dir = Path.Combine(root, relative);
                if (!Directory.Exists(dir))
                {
                    continue;
                }

                foreach (var fileName in KnownLeftoverFileNames)
                {
                    candidates.Add(Path.Combine(dir, fileName));
                }
            }
        }

        try
        {
            var current = TermServiceDllConfig.ReadServiceDll();
            if (!string.IsNullOrWhiteSpace(current)
                && !EngineLayout.IsOurServiceDll(current)
                && !TermServiceDllConfig.IsStockTermsrv(current))
            {
                var dir = Path.GetDirectoryName(Expand(current));
                if (!string.IsNullOrEmpty(dir))
                {
                    foreach (var fileName in KnownLeftoverFileNames)
                    {
                        candidates.Add(Path.Combine(dir, fileName));
                    }
                }
            }
        }
        catch
        {
            // ignore registry read failures during leftover probe
        }

        findings.AddRange(ClassifyLeftoverPaths(candidates));
    }

    private static void ScanTermsrvOnDisk(string termsrvPath, List<EngineCollisionFinding> findings)
    {
        var exists = File.Exists(termsrvPath);
        string? company = null;
        var trustVerified = false;
        if (exists)
        {
            try
            {
                company = FileVersionInfo.GetVersionInfo(termsrvPath).CompanyName;
            }
            catch
            {
                company = null;
            }

            trustVerified = TryVerifyTrust(termsrvPath);
        }

        var systemDir = Path.GetDirectoryName(termsrvPath) ?? Environment.SystemDirectory;
        var backups = KnownTermsrvBackupNames
            .Select(name => Path.Combine(systemDir, name))
            .Where(File.Exists)
            .ToArray();
        findings.AddRange(ClassifyTermsrvSignals(termsrvPath, exists, company, trustVerified, backups));
    }

    private static bool TryVerifyTrust(string path)
    {
        // Trust decision is Authenticode Trusted only. Publisher name is diagnostic elsewhere.
        var result = AuthenticodeVerifier.VerifyFile(path);
        return result.Trusted;
    }

    private static string IdentifyWrapperLabel(string fileName)
    {
        if (KnownForeignWrapperNames.Any(n => string.Equals(n, fileName, StringComparison.OrdinalIgnoreCase)))
        {
            return "RDP Wrapper";
        }

        return string.IsNullOrWhiteSpace(fileName) ? L.Get("engine.finding.unknown") : fileName;
    }

    private static string Expand(string path)
        => Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));

    private static string Truncate(string value, int max)
        => value.Length <= max ? value : value[..(max - 1)] + "…";
}

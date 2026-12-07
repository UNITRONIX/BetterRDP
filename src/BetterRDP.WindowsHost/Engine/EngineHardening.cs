using BetterRDP.Core;
using BetterRDP.Core.Engine;

namespace BetterRDP.WindowsHost.Engine;

/// <summary>
/// Install/Enable gates: payload integrity, optional Authenticode, no disk writes to termsrv.
/// </summary>
public static class EngineHardening
{
    public static EngineIntegrityReport InspectDirectory(string directory)
    {
        var dllPath = Path.Combine(directory, EngineLayout.DllFileName);
        var iniPath = Path.Combine(directory, EngineLayout.IniFileName);
        DiskPatchGuard.EnsureNotTermsrvOnDisk(dllPath, "inspect");
        DiskPatchGuard.EnsureNotTermsrvOnDisk(iniPath, "inspect");

        var manifestPath = Path.Combine(directory, EngineIntegrityManifest.FileName);
        var manifest = EngineIntegrityManifest.TryLoadFile(manifestPath);
        EngineIntegrityVerdict hashVerdict = manifest is null
            ? new EngineIntegrityVerdict(
                EngineIntegrityState.MissingManifest,
                "Brak engine.integrity.json — build developerski bez manifestu SHA-256.")
            : manifest.VerifyDirectory(directory);

        AuthenticodeResult? signature = File.Exists(dllPath)
            ? AuthenticodeVerifier.VerifyFile(dllPath)
            : null;

        return new EngineIntegrityReport(manifest, hashVerdict, signature, dllPath, iniPath);
    }

    public static void EnsureSafeToDeploy(string payloadDirectory)
    {
        var report = InspectDirectory(payloadDirectory);
        if (!File.Exists(report.DllPath) || !File.Exists(report.IniPath))
        {
            throw new HostOperationException("Niekompletny payload silnika (DLL/INI).");
        }

        DiskPatchGuard.EnsureNotTermsrvOnDisk(report.DllPath, "deploy");
        DiskPatchGuard.EnsureNotTermsrvOnDisk(EngineLayout.ProgramFilesDllPath, "deploy");
        DiskPatchGuard.EnsureNotTermsrvOnDisk(EngineLayout.ProgramFilesIniPath, "deploy");

        if (report.Hash.State is EngineIntegrityState.Mismatch or EngineIntegrityState.Invalid)
        {
            throw new HostOperationException(report.Hash.Detail);
        }

        var requireSignature = report.Manifest?.RequireSignature == true
            || string.Equals(
                Environment.GetEnvironmentVariable("BETTERRDP_REQUIRE_SIGNED_ENGINE"),
                "1",
                StringComparison.Ordinal);

        if (requireSignature && (report.Signature is null || !report.Signature.Trusted))
        {
            throw new HostOperationException(
                "Wymagany zaufany podpis Authenticode dla BetterRDP.SessionEngine.dll. "
                + (report.Signature?.Detail ?? "Brak wyniku weryfikacji."));
        }
    }

    public static string FormatSummary(EngineIntegrityReport? report)
    {
        if (report is null)
        {
            return "Brak plików silnika";
        }

        var hash = report.Hash.State switch
        {
            EngineIntegrityState.Trusted => "SHA-256 OK",
            EngineIntegrityState.MissingManifest => "brak manifestu",
            EngineIntegrityState.Mismatch => "SHA-256 MISMATCH",
            EngineIntegrityState.Invalid => "manifest błędny",
            _ => "SHA-256 ?"
        };

        var sig = report.Signature is null
            ? "podpis: brak DLL"
            : report.Signature.Trusted
                ? "Authenticode OK"
                : "Authenticode brak/niezaufany";

        return $"{hash} · {sig}";
    }
}

public sealed record EngineIntegrityReport(
    EngineIntegrityManifest? Manifest,
    EngineIntegrityVerdict Hash,
    AuthenticodeResult? Signature,
    string DllPath,
    string IniPath);

using BetterRDP.Core;
using BetterRDP.Core.Engine;

namespace BetterRDP.WindowsHost.Engine;

/// <summary>
/// Install/Enable gates: payload integrity, optional Authenticode, Microsoft-signed termsrv.
/// </summary>
public static class EngineHardening
{
    public static EngineIntegrityReport InspectPayload(string payloadDirectory)
    {
        var manifestPath = Path.Combine(payloadDirectory, EngineIntegrityManifest.FileName);
        var dllPath = Path.Combine(payloadDirectory, EngineLayout.DllFileName);
        var iniPath = Path.Combine(payloadDirectory, EngineLayout.IniFileName);

        DiskPatchGuard.EnsureNotTermsrvOnDisk(dllPath, "inspect");
        DiskPatchGuard.EnsureNotTermsrvOnDisk(iniPath, "inspect");

        var manifest = EngineIntegrityManifest.TryLoadFile(manifestPath);
        EngineIntegrityVerdict hashVerdict;
        if (manifest is null)
        {
            hashVerdict = new EngineIntegrityVerdict(
                EngineIntegrityState.MissingManifest,
                "Brak engine.integrity.json — build developerski bez manifestu SHA-256.");
        }
        else
        {
            hashVerdict = manifest.VerifyDirectory(payloadDirectory);
        }

        AuthenticodeResult? signature = null;
        if (File.Exists(dllPath))
        {
            signature = AuthenticodeVerifier.VerifyFile(dllPath);
        }

        return new EngineIntegrityReport(manifest, hashVerdict, signature, dllPath, iniPath);
    }

    public static void EnsureSafeToDeploy(string payloadDirectory)
    {
        var report = InspectPayload(payloadDirectory);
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

        if (requireSignature)
        {
            if (report.Signature is null || !report.Signature.Trusted)
            {
                throw new HostOperationException(
                    "Wymagany zaufany podpis Authenticode dla BetterRDP.SessionEngine.dll "
                    + (report.Signature?.Detail ?? "(brak wyniku weryfikacji)."));
            }
        }

        EnsureTermsrvMicrosoftSigned();
    }

    public static void EnsureTermsrvMicrosoftSigned()
    {
        var termsrv = TermServiceDllConfig.DefaultTermsrvPath;
        if (!File.Exists(termsrv))
        {
            throw new HostOperationException("Brak System32\\termsrv.dll — przerwano (ochrona przed patchowaniem).");
        }

        var result = AuthenticodeVerifier.VerifyFile(termsrv);
        if (!result.Trusted || !AuthenticodeVerifier.LooksLikeMicrosoftPublisher(result.Publisher))
        {
            throw new HostOperationException(
                "System32\\termsrv.dll nie ma zaufanego podpisu Microsoft. "
                + "BetterRDP odmawia podpięcia silnika (ochrona przed przypadkowym/zmodyfikowanym termsrv). "
                + result.Detail);
        }
    }

    public static string FormatHealthLine(EngineIntegrityReport? installedReport, AuthenticodeResult? termsrvSignature)
    {
        var parts = new List<string>();
        if (installedReport is null)
        {
            parts.Add("Integralność: brak plików");
        }
        else
        {
            parts.Add(installedReport.Hash.State switch
            {
                EngineIntegrityState.Trusted => "Integralność: OK",
                EngineIntegrityState.MissingManifest => "Integralność: brak manifestu",
                EngineIntegrityState.Mismatch => "Integralność: MISMATCH",
                EngineIntegrityState.Invalid => "Integralność: błąd",
                _ => "Integralność: ?"
            });

            if (installedReport.Signature is null)
            {
                parts.Add("Podpis silnika: brak DLL");
            }
            else if (installedReport.Signature.Trusted)
            {
                parts.Add("Podpis silnika: OK");
            }
            else
            {
                parts.Add("Podpis silnika: brak/niezaufany");
            }
        }

        if (termsrvSignature is null)
        {
            parts.Add("Podpis termsrv: ?");
        }
        else if (termsrvSignature.Trusted && AuthenticodeVerifier.LooksLikeMicrosoftPublisher(termsrvSignature.Publisher))
        {
            parts.Add("Podpis termsrv: Microsoft");
        }
        else
        {
            parts.Add("Podpis termsrv: podejrzany");
        }

        return string.Join(" · ", parts);
    }
}

public sealed record EngineIntegrityReport(
    EngineIntegrityManifest? Manifest,
    EngineIntegrityVerdict Hash,
    AuthenticodeResult? Signature,
    string DllPath,
    string IniPath);

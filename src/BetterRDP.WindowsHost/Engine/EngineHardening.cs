using BetterRDP.Core;
using BetterRDP.Core.Engine;

namespace BetterRDP.WindowsHost.Engine;

/// <summary>
/// Install/Enable gates: payload integrity, optional Authenticode, no disk writes to termsrv.
/// </summary>
public static class EngineHardening
{
    /// <summary>
    /// Opt-in developer bypass for missing <c>engine.integrity.json</c>.
    /// Release Deploy/Enable must not rely on this — set only for local unsigned builds.
    /// </summary>
    public const string AllowDevEngineWithoutManifestEnv = "BETTERRDP_ALLOW_DEV_ENGINE";

    public static EngineIntegrityReport InspectDirectory(string directory)
    {
        var dllPath = Path.Combine(directory, EngineLayout.DllFileName);
        var iniPath = Path.Combine(directory, EngineLayout.IniFileName);
        DiskPatchGuard.EnsureNotTermsrvOnDisk(dllPath, "inspect");
        DiskPatchGuard.EnsureNotTermsrvOnDisk(iniPath, "inspect");

        var manifestPath = Path.Combine(directory, EngineIntegrityManifest.FileName);
        var (manifest, hashVerdict) = LoadAndVerifyManifest(manifestPath, directory);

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

        if (report.Hash.State is EngineIntegrityState.Mismatch
            or EngineIntegrityState.Invalid
            or EngineIntegrityState.MissingManifest)
        {
            if (report.Hash.State == EngineIntegrityState.MissingManifest
                && IsDevEngineWithoutManifestAllowed())
            {
                // Explicit owner-approved local bypass only.
            }
            else
            {
                throw new HostOperationException(report.Hash.Detail);
            }
        }

        var requireSignature = report.Manifest?.RequireSignature == true
            || string.Equals(
                Environment.GetEnvironmentVariable("BETTERRDP_REQUIRE_SIGNED_ENGINE"),
                "1",
                StringComparison.Ordinal);

        if (requireSignature)
        {
            if (report.Signature is null)
            {
                throw new HostOperationException(
                    "Wymagany zaufany podpis Authenticode dla BetterRDP.SessionEngine.dll. Brak wyniku weryfikacji.");
            }

            if (report.Signature.Revocation == AuthenticodeRevocation.Revoked)
            {
                throw new HostOperationException(
                    "Odrzucono silnik: certyfikat Authenticode został odwołany. " + report.Signature.Detail);
            }

            if (!report.Signature.Trusted)
            {
                throw new HostOperationException(
                    "Wymagany zaufany podpis Authenticode dla BetterRDP.SessionEngine.dll. "
                    + report.Signature.Detail);
            }

            var requireRevocation = string.Equals(
                Environment.GetEnvironmentVariable("BETTERRDP_REQUIRE_REVOCATION_CHECK"),
                "1",
                StringComparison.Ordinal);
            if (requireRevocation && report.Signature.Revocation == AuthenticodeRevocation.CheckUnavailable)
            {
                throw new HostOperationException(
                    "Wymagane sprawdzenie odwołania certyfikatu, ale weryfikacja CRL/OCSP jest niedostępna (tryb offline). "
                    + report.Signature.Detail);
            }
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
                ? report.Signature.Revocation == AuthenticodeRevocation.CheckUnavailable
                    ? "Authenticode OK (revocation niedostępne)"
                    : "Authenticode OK"
                : report.Signature.Revocation == AuthenticodeRevocation.Revoked
                    ? "Authenticode odwołany"
                    : "Authenticode brak/niezaufany";

        return $"{hash} · {sig}";
    }

    private static (EngineIntegrityManifest? Manifest, EngineIntegrityVerdict Verdict) LoadAndVerifyManifest(
        string manifestPath,
        string directory)
    {
        if (!File.Exists(manifestPath))
        {
            return (null, new EngineIntegrityVerdict(
                EngineIntegrityState.MissingManifest,
                "Brak engine.integrity.json — Deploy/Enable zablokowane. "
                + $"Dla lokalnego buildu developerskiego ustaw {AllowDevEngineWithoutManifestEnv}=1."));
        }

        string json;
        try
        {
            json = File.ReadAllText(manifestPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return (null, new EngineIntegrityVerdict(
                EngineIntegrityState.Invalid,
                $"Nie udało się odczytać engine.integrity.json: {exception.Message}"));
        }

        var manifest = EngineIntegrityManifest.TryParse(json);
        if (manifest is null)
        {
            return (null, new EngineIntegrityVerdict(
                EngineIntegrityState.Invalid,
                "Niepoprawny engine.integrity.json (nieczytelny lub pusty manifest)."));
        }

        return (manifest, manifest.VerifyDirectory(directory));
    }

    private static bool IsDevEngineWithoutManifestAllowed()
        => string.Equals(
            Environment.GetEnvironmentVariable(AllowDevEngineWithoutManifestEnv),
            "1",
            StringComparison.Ordinal);
}

public sealed record EngineIntegrityReport(
    EngineIntegrityManifest? Manifest,
    EngineIntegrityVerdict Hash,
    AuthenticodeResult? Signature,
    string DllPath,
    string IniPath);

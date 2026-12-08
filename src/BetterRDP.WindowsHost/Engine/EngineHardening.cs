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
            throw new HostOperationException(
                L.Get("engine.payload.incomplete"),
                HostErrorCodes.EnginePayload);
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
                throw new HostOperationException(report.Hash.Detail, HostErrorCodes.EnginePayload);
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
                    L.Get("engine.signature.missing"),
                    HostErrorCodes.EnginePayload);
            }

            if (report.Signature.Revocation == AuthenticodeRevocation.Revoked)
            {
                throw new HostOperationException(
                    L.Format("engine.signature.revoked", ("detail", report.Signature.Detail)),
                    HostErrorCodes.EnginePayload);
            }

            if (!report.Signature.Trusted)
            {
                throw new HostOperationException(
                    L.Format("engine.signature.untrusted", ("detail", report.Signature.Detail)),
                    HostErrorCodes.EnginePayload);
            }

            var requireRevocation = string.Equals(
                Environment.GetEnvironmentVariable("BETTERRDP_REQUIRE_REVOCATION_CHECK"),
                "1",
                StringComparison.Ordinal);
            if (requireRevocation && report.Signature.Revocation == AuthenticodeRevocation.CheckUnavailable)
            {
                throw new HostOperationException(
                    L.Format("engine.signature.revocation", ("detail", report.Signature.Detail)),
                    HostErrorCodes.EnginePayload);
            }
        }
    }

    public static string FormatSummary(EngineIntegrityReport? report)
    {
        if (report is null)
        {
            return L.Get("engine.files.none");
        }

        var hash = report.Hash.State switch
        {
            EngineIntegrityState.Trusted => L.Get("engine.summary.hash.ok"),
            EngineIntegrityState.MissingManifest => L.Get("engine.summary.hash.nomanifest"),
            EngineIntegrityState.Mismatch => L.Get("engine.summary.hash.mismatch"),
            EngineIntegrityState.Invalid => L.Get("engine.summary.hash.invalid"),
            _ => L.Get("engine.summary.hash.unknown")
        };

        var sig = report.Signature is null
            ? L.Get("engine.summary.sig.nodll")
            : report.Signature.Trusted
                ? report.Signature.Revocation == AuthenticodeRevocation.CheckUnavailable
                    ? L.Get("engine.summary.sig.okoffline")
                    : L.Get("engine.summary.sig.ok")
                : report.Signature.Revocation == AuthenticodeRevocation.Revoked
                    ? L.Get("engine.summary.sig.revoked")
                    : L.Get("engine.summary.sig.untrusted");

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
                L.Format("engine.manifest.missing", ("name", AllowDevEngineWithoutManifestEnv))));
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
                L.Format("engine.manifest.readfailed", ("detail", exception.Message))));
        }

        var manifest = EngineIntegrityManifest.TryParse(json);
        if (manifest is null)
        {
            return (null, new EngineIntegrityVerdict(
                EngineIntegrityState.Invalid,
                L.Get("engine.manifest.invalid")));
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

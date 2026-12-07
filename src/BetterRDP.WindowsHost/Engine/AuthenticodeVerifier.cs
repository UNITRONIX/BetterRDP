using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace BetterRDP.WindowsHost.Engine;

/// <summary>WinVerifyTrust + certificate subject helpers for engine / termsrv files.</summary>
[SupportedOSPlatform("windows")]
public static class AuthenticodeVerifier
{
    private static readonly IntPtr InvalidHandle = new(-1);
    private static readonly Guid WintrustActionGenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    private const uint WtdUiNone = 2;
    private const uint WtdChoiceFile = 1;
    private const uint WtdRevokeNone = 0;
    private const uint WtdRevokeWholeChain = 1;
    private const uint WtdCacheOnlyUrlRetrieval = 0x00001000;

    // wintrust.h / winerror.h
    private const int TrustENosignature = unchecked((int)0x800B0100);
    private const int CertERevoked = unchecked((int)0x800B010C);
    private const int CertERevocationFailure = unchecked((int)0x800B010E);
    private const int CryptENoRevocationCheck = unchecked((int)0x80092012);
    private const int CryptERevocationOffline = unchecked((int)0x80092013);

    public static AuthenticodeResult VerifyFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return new AuthenticodeResult(
                Signed: false,
                Trusted: false,
                Publisher: null,
                Detail: "Plik nie istnieje.",
                Revocation: AuthenticodeRevocation.NotChecked);
        }

        var publisher = TryReadPublisher(path);
        var trust = EvaluateTrust(path);
        if (trust.Status == TrustEvaluation.Trusted)
        {
            return new AuthenticodeResult(
                Signed: true,
                Trusted: true,
                Publisher: publisher,
                Detail: publisher is null
                    ? "Authenticode OK."
                    : $"Authenticode OK ({publisher}).",
                Revocation: trust.Revocation);
        }

        if (trust.Status == TrustEvaluation.Revoked)
        {
            return new AuthenticodeResult(
                Signed: true,
                Trusted: false,
                Publisher: publisher,
                Detail: "Certyfikat Authenticode został odwołany.",
                Revocation: AuthenticodeRevocation.Revoked);
        }

        if (trust.Status == TrustEvaluation.RevocationUnavailable)
        {
            // Chain validated without a live CRL/OCSP answer — trusted for deploy unless
            // BETTERRDP_REQUIRE_REVOCATION_CHECK=1 forces a hard failure.
            return new AuthenticodeResult(
                Signed: true,
                Trusted: true,
                Publisher: publisher,
                Detail: "Authenticode OK, ale sprawdzenie odwołania (CRL/OCSP) było niedostępne.",
                Revocation: AuthenticodeRevocation.CheckUnavailable);
        }

        return new AuthenticodeResult(
            Signed: publisher is not null || trust.Status != TrustEvaluation.NotSigned,
            Trusted: false,
            Publisher: publisher,
            Detail: publisher is null
                ? "Brak zaufanego podpisu Authenticode."
                : $"Podpis obecny, ale niedostatecznie zaufany ({publisher}).",
            Revocation: trust.Revocation);
    }

    public static bool LooksLikeMicrosoftPublisher(string? publisher)
        => !string.IsNullOrWhiteSpace(publisher)
           && (publisher.Contains("Microsoft", StringComparison.OrdinalIgnoreCase)
               || publisher.Contains("Windows Publisher", StringComparison.OrdinalIgnoreCase));

    private static string? TryReadPublisher(string path)
    {
        try
        {
            using var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(path));
            var simple = cert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);
            if (!string.IsNullOrWhiteSpace(simple))
            {
                return simple;
            }

            return string.IsNullOrWhiteSpace(cert.Subject) ? null : cert.Subject;
        }
        catch (Exception exception) when (exception is CryptographicException or Win32Exception or ArgumentException)
        {
            return null;
        }
    }

    private static (TrustEvaluation Status, AuthenticodeRevocation Revocation) EvaluateTrust(string filePath)
    {
        // Prefer online whole-chain revocation. If CRL/OCSP cannot be reached, retry with
        // cache-only retrieval so offline hosts still distinguish revoke-from-cache vs unavailable.
        var online = WinVerify(filePath, WtdRevokeWholeChain, dwProvFlags: 0);
        if (online == 0)
        {
            return (TrustEvaluation.Trusted, AuthenticodeRevocation.Checked);
        }

        if (online == CertERevoked)
        {
            return (TrustEvaluation.Revoked, AuthenticodeRevocation.Revoked);
        }

        if (IsRevocationInfrastructureFailure(online))
        {
            var cached = WinVerify(filePath, WtdRevokeWholeChain, WtdCacheOnlyUrlRetrieval);
            if (cached == 0)
            {
                return (TrustEvaluation.RevocationUnavailable, AuthenticodeRevocation.CheckUnavailable);
            }

            if (cached == CertERevoked)
            {
                return (TrustEvaluation.Revoked, AuthenticodeRevocation.Revoked);
            }

            if (IsRevocationInfrastructureFailure(cached))
            {
                // Fall back to signature/chain without revocation so offline install can proceed;
                // callers that require a live check use BETTERRDP_REQUIRE_REVOCATION_CHECK=1.
                var noRevoke = WinVerify(filePath, WtdRevokeNone, dwProvFlags: 0);
                if (noRevoke == 0)
                {
                    return (TrustEvaluation.RevocationUnavailable, AuthenticodeRevocation.CheckUnavailable);
                }

                return ClassifyFailure(noRevoke);
            }

            return ClassifyFailure(cached);
        }

        return ClassifyFailure(online);
    }

    private static (TrustEvaluation Status, AuthenticodeRevocation Revocation) ClassifyFailure(int status)
    {
        if (status == CertERevoked)
        {
            return (TrustEvaluation.Revoked, AuthenticodeRevocation.Revoked);
        }

        if (status == TrustENosignature)
        {
            return (TrustEvaluation.NotSigned, AuthenticodeRevocation.NotChecked);
        }

        if (IsRevocationInfrastructureFailure(status))
        {
            return (TrustEvaluation.RevocationUnavailable, AuthenticodeRevocation.CheckUnavailable);
        }

        return (TrustEvaluation.Untrusted, AuthenticodeRevocation.NotChecked);
    }

    private static bool IsRevocationInfrastructureFailure(int status)
        => status is CertERevocationFailure or CryptENoRevocationCheck or CryptERevocationOffline;

    private static int WinVerify(string filePath, uint revocationChecks, uint dwProvFlags)
    {
        var fileInfo = new WINTRUST_FILE_INFO
        {
            cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(),
            pcwszFilePath = filePath,
            hFile = IntPtr.Zero,
            pgKnownSubject = IntPtr.Zero
        };

        var fileInfoPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
        try
        {
            Marshal.StructureToPtr(fileInfo, fileInfoPtr, fDeleteOld: false);
            var data = new WINTRUST_DATA
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                pPolicyCallbackData = IntPtr.Zero,
                pSIPClientData = IntPtr.Zero,
                dwUIChoice = WtdUiNone,
                fdwRevocationChecks = revocationChecks,
                dwUnionChoice = WtdChoiceFile,
                pFile = fileInfoPtr,
                dwStateAction = 0,
                hWVTStateData = IntPtr.Zero,
                pwszURLReference = IntPtr.Zero,
                dwProvFlags = dwProvFlags,
                dwUIContext = 0
            };

            var action = WintrustActionGenericVerifyV2;
            return WinVerifyTrust(InvalidHandle, ref action, ref data);
        }
        catch
        {
            return TrustENosignature;
        }
        finally
        {
            Marshal.FreeHGlobal(fileInfoPtr);
        }
    }

    private enum TrustEvaluation
    {
        Trusted,
        Untrusted,
        NotSigned,
        Revoked,
        RevocationUnavailable
    }

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false, CharSet = CharSet.Unicode)]
    private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid pgActionID, ref WINTRUST_DATA pWVTData);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_FILE_INFO
    {
        public uint cbStruct;
        public string pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINTRUST_DATA
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
    }
}

public enum AuthenticodeRevocation
{
    NotChecked,
    Checked,
    CheckUnavailable,
    Revoked
}

public sealed record AuthenticodeResult(
    bool Signed,
    bool Trusted,
    string? Publisher,
    string Detail,
    AuthenticodeRevocation Revocation = AuthenticodeRevocation.NotChecked);

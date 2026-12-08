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
    private const uint WtdChoiceCatalog = 2;
    private const uint WtdRevokeNone = 0;
    private const uint WtdRevokeWholeChain = 1;
    private const uint WtdUseLocalMachineCerts = 0x00000008;
    private const uint WtdRevocationCheckNone = 0x00000010;
    private const uint WtdCacheOnlyUrlRetrieval = 0x00001000;
    private const uint GenericRead = 0x80000000;
    private const uint FileShareAll = 0x7;
    private const uint OpenExisting = 3;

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
                Detail: L.Get("engine.signature.filenotfound"),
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
                    ? L.Get("engine.signature.ok")
                    : L.Format("engine.signature.okpublisher", ("name", publisher)),
                Revocation: trust.Revocation);
        }

        if (trust.Status == TrustEvaluation.Revoked)
        {
            return new AuthenticodeResult(
                Signed: true,
                Trusted: false,
                Publisher: publisher,
                Detail: L.Get("engine.signature.revokeddetail"),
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
                Detail: L.Get("engine.signature.offline"),
                Revocation: AuthenticodeRevocation.CheckUnavailable);
        }

        // System binaries such as termsrv.dll are catalog-signed. WTD_CHOICE_FILE
        // returns TRUST_E_NOSIGNATURE; the file hash is trusted only when a system catalog covers it.
        if (trust.Status is TrustEvaluation.NotSigned or TrustEvaluation.Untrusted
            && TryVerifySystemCatalog(path))
        {
            return new AuthenticodeResult(
                Signed: true,
                Trusted: true,
                Publisher: publisher,
                Detail: publisher is null
                    ? L.Get("engine.signature.catalog")
                    : L.Format("engine.signature.catalogpublisher", ("name", publisher)),
                Revocation: AuthenticodeRevocation.NotChecked);
        }

        return new AuthenticodeResult(
            Signed: publisher is not null || trust.Status != TrustEvaluation.NotSigned,
            Trusted: false,
            Publisher: publisher,
            Detail: publisher is null
                ? L.Get("engine.signature.missingtrust")
                : L.Format("engine.signature.untrustedpublisher", ("name", publisher)),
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
                dwUIContext = 0,
                pSignatureSettings = IntPtr.Zero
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
        public IntPtr pSignatureSettings;
    }

    private static bool TryVerifySystemCatalog(string path)
    {
        var file = CreateFileW(path, GenericRead, FileShareAll, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (file == IntPtr.Zero || file == InvalidHandle)
        {
            return false;
        }

        try
        {
            foreach (var algorithm in new[] { "SHA256", "SHA1" })
            {
                if (!CryptCATAdminAcquireContext2(out var admin, IntPtr.Zero, algorithm, IntPtr.Zero, 0)
                    || admin == IntPtr.Zero)
                {
                    continue;
                }

                try
                {
                    var hashLen = 0u;
                    if (!CryptCATAdminCalcHashFromFileHandle2(admin, file, ref hashLen, null, 0)
                        || hashLen == 0
                        || hashLen > 64)
                    {
                        continue;
                    }

                    var hash = new byte[hashLen];
                    if (!CryptCATAdminCalcHashFromFileHandle2(admin, file, ref hashLen, hash, 0))
                    {
                        continue;
                    }

                    var info = CryptCATAdminEnumCatalogFromHash(admin, hash, hashLen, 0, IntPtr.Zero);
                    if (info == IntPtr.Zero)
                    {
                        continue;
                    }

                    try
                    {
                        var catalog = new CATALOG_INFO { cbStruct = (uint)Marshal.SizeOf<CATALOG_INFO>() };
                        if (!CryptCATCatalogInfoFromContext(info, ref catalog, 0)
                            || string.IsNullOrWhiteSpace(catalog.wszCatalogFile))
                        {
                            continue;
                        }

                        if (WinVerifyCatalog(admin, path, file, hash, catalog.wszCatalogFile) == 0)
                        {
                            return true;
                        }
                    }
                    finally
                    {
                        CryptCATAdminReleaseCatalogContext(admin, info, 0);
                    }
                }
                finally
                {
                    CryptCATAdminReleaseContext(admin, 0);
                }
            }
        }
        finally
        {
            CloseHandle(file);
        }

        return false;
    }

    private static int WinVerifyCatalog(IntPtr admin, string filePath, IntPtr file, byte[] hash, string catalogPath)
    {
        var tag = Convert.ToHexString(hash);
        var catalogPtr = Marshal.StringToHGlobalUni(catalogPath);
        var tagPtr = Marshal.StringToHGlobalUni(tag);
        var filePtr = Marshal.StringToHGlobalUni(filePath);
        var hashPtr = Marshal.AllocHGlobal(hash.Length);
        var memberPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_CATALOG_INFO>());
        try
        {
            Marshal.Copy(hash, 0, hashPtr, hash.Length);
            var member = new WINTRUST_CATALOG_INFO
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_CATALOG_INFO>(),
                dwCatalogVersion = 0,
                pcwszCatalogFilePath = catalogPtr,
                pcwszMemberTag = tagPtr,
                pcwszMemberFilePath = filePtr,
                hMemberFile = file,
                pbCalculatedFileHash = hashPtr,
                cbCalculatedFileHash = (uint)hash.Length,
                pcCatalogContext = IntPtr.Zero,
                hCatAdmin = admin
            };
            Marshal.StructureToPtr(member, memberPtr, fDeleteOld: false);
            var data = new WINTRUST_DATA
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                pPolicyCallbackData = IntPtr.Zero,
                pSIPClientData = IntPtr.Zero,
                dwUIChoice = WtdUiNone,
                fdwRevocationChecks = WtdRevokeNone,
                dwUnionChoice = WtdChoiceCatalog,
                pFile = memberPtr,
                dwStateAction = 0,
                hWVTStateData = IntPtr.Zero,
                pwszURLReference = IntPtr.Zero,
                dwProvFlags = WtdCacheOnlyUrlRetrieval | WtdRevocationCheckNone | WtdUseLocalMachineCerts,
                dwUIContext = 0,
                pSignatureSettings = IntPtr.Zero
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
            Marshal.FreeHGlobal(memberPtr);
            Marshal.FreeHGlobal(hashPtr);
            Marshal.FreeHGlobal(filePtr);
            Marshal.FreeHGlobal(tagPtr);
            Marshal.FreeHGlobal(catalogPtr);
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFileW(
        string fileName,
        uint desiredAccess,
        uint shareMode,
        IntPtr securityAttributes,
        uint creationDisposition,
        uint flagsAndAttributes,
        IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CryptCATAdminAcquireContext2(
        out IntPtr phCatAdmin,
        IntPtr pgSubsystem,
        string pwszHashAlgorithm,
        IntPtr pStrongHashPolicy,
        uint dwFlags);

    [DllImport("wintrust.dll", SetLastError = true)]
    private static extern bool CryptCATAdminCalcHashFromFileHandle2(
        IntPtr hCatAdmin,
        IntPtr hFile,
        ref uint pcbHash,
        byte[]? pbHash,
        uint dwFlags);

    [DllImport("wintrust.dll", SetLastError = true)]
    private static extern IntPtr CryptCATAdminEnumCatalogFromHash(
        IntPtr hCatAdmin,
        byte[] pbHash,
        uint cbHash,
        uint dwFlags,
        IntPtr phPrevCatInfo);

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CryptCATCatalogInfoFromContext(
        IntPtr hCatInfo,
        ref CATALOG_INFO psCatInfo,
        uint dwFlags);

    [DllImport("wintrust.dll", SetLastError = true)]
    private static extern bool CryptCATAdminReleaseCatalogContext(IntPtr hCatAdmin, IntPtr hCatInfo, uint dwFlags);

    [DllImport("wintrust.dll", SetLastError = true)]
    private static extern bool CryptCATAdminReleaseContext(IntPtr hCatAdmin, uint dwFlags);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CATALOG_INFO
    {
        public uint cbStruct;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string wszCatalogFile;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINTRUST_CATALOG_INFO
    {
        public uint cbStruct;
        public uint dwCatalogVersion;
        public IntPtr pcwszCatalogFilePath;
        public IntPtr pcwszMemberTag;
        public IntPtr pcwszMemberFilePath;
        public IntPtr hMemberFile;
        public IntPtr pbCalculatedFileHash;
        public uint cbCalculatedFileHash;
        public IntPtr pcCatalogContext;
        public IntPtr hCatAdmin;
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

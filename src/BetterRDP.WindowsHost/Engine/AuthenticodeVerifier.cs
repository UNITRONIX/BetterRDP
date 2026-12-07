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

    public static AuthenticodeResult VerifyFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return new AuthenticodeResult(false, false, null, "Plik nie istnieje.");
        }

        string? publisher = TryReadPublisher(path);
        var trustOk = IsTrusted(path) || LooksLikeMicrosoftPublisher(publisher);
        if (!trustOk)
        {
            return new AuthenticodeResult(
                Signed: publisher is not null,
                Trusted: false,
                Publisher: publisher,
                Detail: publisher is null
                    ? "Brak zaufanego podpisu Authenticode."
                    : $"Podpis/wydawca nieufny: {publisher}.");
        }

        return new AuthenticodeResult(
            Signed: true,
            Trusted: true,
            Publisher: publisher,
            Detail: publisher is null
                ? "Authenticode OK."
                : $"Authenticode OK ({publisher}).");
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

    private static bool IsTrusted(string filePath)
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
                dwUIChoice = 2, // WTD_UI_NONE
                fdwRevocationChecks = 0, // WTD_REVOKE_NONE
                dwUnionChoice = 1, // WTD_CHOICE_FILE
                pFile = fileInfoPtr,
                dwStateAction = 0,
                hWVTStateData = IntPtr.Zero,
                pwszURLReference = IntPtr.Zero,
                dwProvFlags = 0,
                dwUIContext = 0
            };

            var action = WintrustActionGenericVerifyV2;
            return WinVerifyTrust(InvalidHandle, ref action, ref data) == 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            Marshal.FreeHGlobal(fileInfoPtr);
        }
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

public sealed record AuthenticodeResult(bool Signed, bool Trusted, string? Publisher, string Detail);

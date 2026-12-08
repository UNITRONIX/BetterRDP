using System.Runtime.InteropServices;
using System.Security.Principal;
using BetterRDP.Core;

namespace BetterRDP.WindowsHost.Security;

/// <summary>Win32 CredUI prompt that verifies a local Administrators membership.</summary>
internal static class WindowsCredentialPrompt
{
    public static bool TryAuthenticateAdministrator(IntPtr ownerHwnd, out string? errorMessage, out string? errorCode)
    {
        errorMessage = null;
        errorCode = null;
        var uiInfo = new CredUiInfo
        {
            Size = Marshal.SizeOf<CredUiInfo>(),
            Parent = ownerHwnd,
            MessageText = L.Get("security.prompt.message"),
            CaptionText = L.Get("security.prompt.caption")
        };

        uint authPackage = 0;
        var outAuthBuffer = IntPtr.Zero;
        uint outAuthBufferSize = 0;
        var save = false;
        // CREDUIWIN_GENERIC alone — ENUMERATE_ADMINS with GENERIC returns ERROR_INVALID_PARAMETER (87).
        // Avoid CREDUIWIN_SECURE_PROMPT (SAM issues) and CREDUIWIN_CHECKBOX (save-password UX).
        var flags = CredUiWinGeneric;

        var prompt = CredUIPromptForWindowsCredentials(
            ref uiInfo,
            0,
            ref authPackage,
            IntPtr.Zero,
            0,
            out outAuthBuffer,
            out outAuthBufferSize,
            ref save,
            flags);

        if (prompt != 0)
        {
            if (prompt == ErrorCancelled)
            {
                errorMessage = L.Get("security.prompt.cancelled");
                return false;
            }

            errorMessage = L.Format("security.prompt.failed", ("status", prompt));
            return false;
        }

        var userBuffer = new char[CredMaxUsernameLength + 1];
        var domainBuffer = new char[CredMaxDomainLength + 1];
        var passwordBuffer = new char[CredMaxPasswordLength + 1];
        var userLen = (uint)userBuffer.Length;
        var domainLen = (uint)domainBuffer.Length;
        var passwordLen = (uint)passwordBuffer.Length;

        try
        {
            if (!CredUnPackAuthenticationBuffer(
                    0,
                    outAuthBuffer,
                    outAuthBufferSize,
                    userBuffer,
                    ref userLen,
                    domainBuffer,
                    ref domainLen,
                    passwordBuffer,
                    ref passwordLen))
            {
                errorMessage = L.Get("security.prompt.unpack");
                return false;
            }

            var user = Unpack(userBuffer, userLen);
            var domain = Unpack(domainBuffer, domainLen);
            var password = Unpack(passwordBuffer, passwordLen);

            if (string.IsNullOrWhiteSpace(user))
            {
                errorMessage = L.Get("security.prompt.account");
                return false;
            }

            NormalizeAccount(ref user, ref domain);

            if (!TryLogonAdministrator(user, domain, password, out var token, out var logonError, out var logonCode))
            {
                errorMessage = logonError;
                errorCode = logonCode;
                return false;
            }

            try
            {
                using var identity = new WindowsIdentity(token);
                var principal = new WindowsPrincipal(identity);
                if (!principal.IsInRole(WindowsBuiltInRole.Administrator))
                {
                    errorMessage = L.Get("security.prompt.notadmin");
                    return false;
                }

                return true;
            }
            finally
            {
                if (token != IntPtr.Zero)
                {
                    CloseHandle(token);
                }
            }
        }
        finally
        {
            if (outAuthBuffer != IntPtr.Zero && outAuthBufferSize > 0)
            {
                // RtlSecureZeroMemory is not a stable ntdll export for P/Invoke on all builds.
                ZeroMemory(outAuthBuffer, (int)outAuthBufferSize);
                Marshal.FreeCoTaskMem(outAuthBuffer);
            }

            Array.Clear(passwordBuffer);
        }
    }

    private static void NormalizeAccount(ref string user, ref string domain)
    {
        user = user.Trim();
        domain = domain.Trim();

        // CredUI sometimes returns DOMAIN\user entirely in the username field.
        var slash = user.LastIndexOf('\\');
        if (slash > 0)
        {
            if (string.IsNullOrWhiteSpace(domain))
            {
                domain = user[..slash];
            }

            user = user[(slash + 1)..];
        }

        if (string.Equals(domain, ".", StringComparison.Ordinal)
            || string.Equals(domain, Environment.MachineName, StringComparison.OrdinalIgnoreCase))
        {
            domain = ".";
        }
    }

    private static bool TryLogonAdministrator(
        string user,
        string domain,
        string password,
        out IntPtr token,
        out string errorMessage,
        out string? errorCode)
    {
        token = IntPtr.Zero;
        errorMessage = string.Empty;
        errorCode = null;

        // Prefer NETWORK for password verification; fall back to INTERACTIVE.
        // Empty domain → "." (local SAM), which LogonUser expects for local accounts.
        var domainForLogon = string.IsNullOrWhiteSpace(domain) ? "." : domain;
        var lastError = 0;

        foreach (var logonType in new[] { LogonNetwork, LogonInteractive })
        {
            if (LogonUser(user, domainForLogon, password, logonType, ProviderDefault, out token))
            {
                return true;
            }

            lastError = Marshal.GetLastWin32Error();

            // Retry once with null domain when "." failed (some builds prefer null).
            if (string.Equals(domainForLogon, ".", StringComparison.Ordinal)
                && LogonUser(user, null, password, logonType, ProviderDefault, out token))
            {
                return true;
            }

            lastError = Marshal.GetLastWin32Error();
        }

        switch (lastError)
        {
            case 1326:
                errorMessage = L.Get("security.logon.badpassword");
                break;
            case 1327:
                errorMessage = L.Get("security.logon.locked");
                break;
            case 1330:
                errorMessage = L.Get("security.logon.expired");
                errorCode = HostErrorCodes.PasswordExpired;
                break;
            case 1385:
                errorMessage = L.Get("security.logon.denied");
                break;
            // ERROR_PASSWORD_MUST_CHANGE
            case 1909:
                errorMessage = L.Get("security.logon.mustchange");
                errorCode = HostErrorCodes.PasswordMustChange;
                break;
            default:
                errorMessage = L.Format("security.logon.failed", ("status", lastError));
                break;
        }

        return false;
    }

    private static string Unpack(char[] buffer, uint reportedLength)
    {
        var limit = Math.Min(buffer.Length, (int)reportedLength);
        var end = Array.IndexOf(buffer, '\0', 0, limit);
        if (end < 0)
        {
            end = limit;
        }

        return new string(buffer, 0, end);
    }

    private static void ZeroMemory(IntPtr buffer, int length)
    {
        for (var offset = 0; offset < length; offset++)
        {
            Marshal.WriteByte(buffer, offset, 0);
        }
    }

    private const int ErrorCancelled = 1223;
    private const int CredMaxUsernameLength = 513;
    private const int CredMaxDomainLength = 256;
    private const int CredMaxPasswordLength = 256;
    private const uint CredUiWinGeneric = 0x1;
    private const int LogonInteractive = 2;
    private const int LogonNetwork = 3;
    private const int ProviderDefault = 0;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CredUiInfo
    {
        public int Size;
        public IntPtr Parent;
        public string? MessageText;
        public string? CaptionText;
        public IntPtr Banner;
    }

    [DllImport("credui.dll", CharSet = CharSet.Unicode)]
    private static extern int CredUIPromptForWindowsCredentials(
        ref CredUiInfo uiInfo,
        int authError,
        ref uint authPackage,
        IntPtr inAuthBuffer,
        uint inAuthBufferSize,
        out IntPtr outAuthBuffer,
        out uint outAuthBufferSize,
        ref bool save,
        uint flags);

    [DllImport("credui.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredUnPackAuthenticationBuffer(
        int flags,
        IntPtr authBuffer,
        uint authBufferSize,
        char[] userName,
        ref uint maxUserName,
        char[] domainName,
        ref uint maxDomainName,
        char[] password,
        ref uint maxPassword);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool LogonUser(
        string userName,
        string? domain,
        string password,
        int logonType,
        int logonProvider,
        out IntPtr token);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);
}

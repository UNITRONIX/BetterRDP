using System.Security.Cryptography;
using System.Text;
using BetterRDP.Core.Connector;

namespace BetterRDP.WindowsHost.Connector;

/// <summary>
/// Protects the paired host identity key with machine-scoped DPAPI so both the
/// LocalSystem connector service and an elevated HostApp can load it.
/// </summary>
public static class ConnectorIdentityProtection
{
    public const string DpapiMarker = "dpapi";
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("BetterRDP-BetterDesk-Identity-v1");

    public static string ProtectBase64(byte[] pkcs8)
    {
        ArgumentNullException.ThrowIfNull(pkcs8);
        var protectedBytes = ProtectedData.Protect(pkcs8, Entropy, DataProtectionScope.LocalMachine);
        return Convert.ToBase64String(protectedBytes);
    }

    public static byte[] UnprotectToPkcs8(BetterDeskConnectorConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var blob = Convert.FromBase64String(config.IdentityKeyPkcs8Base64);
        if (string.Equals(config.IdentityKeyProtection, DpapiMarker, StringComparison.OrdinalIgnoreCase))
            return ProtectedData.Unprotect(blob, Entropy, DataProtectionScope.LocalMachine);
        // Legacy plain text configs are migrated by ConnectorConfigStore.Load.
        return blob;
    }

    public static bool IsLegacyPlaintext(BetterDeskConnectorConfig config) =>
        !string.Equals(config.IdentityKeyProtection, DpapiMarker, StringComparison.OrdinalIgnoreCase);
}

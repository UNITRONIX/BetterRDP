using System.Security.Cryptography;
using System.Text;

namespace BetterRDP.Connector;

/// <summary>
/// Builds the short RDP ClientName (Windows truncates it to 15 characters)
/// used to match the native Windows session in WTS. The first 10 characters
/// identify this BetterRDP device for orphan cleanup.
/// </summary>
public static class SessionClientName
{
    public const int MaxWindowsLength = 15;
    public const string Prefix = "BRDP";

    public static string DevicePrefix(string deviceId)
    {
        var normalized = (deviceId ?? string.Empty).Trim().ToUpperInvariant();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return Prefix + Convert.ToHexString(hash, 0, 3);
    }

    public static string Create(string deviceId)
    {
        var prefix = DevicePrefix(deviceId);
        var random = RandomNumberGenerator.GetHexString(5).ToUpperInvariant();
        return prefix + random;
    }

    public static bool IsGenerated(string? clientName)
    {
        if (string.IsNullOrEmpty(clientName) || clientName.Length != MaxWindowsLength)
        {
            return false;
        }

        if (!clientName.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        for (var index = Prefix.Length; index < clientName.Length; index++)
        {
            var value = clientName[index];
            if (!Uri.IsHexDigit(value))
            {
                return false;
            }
        }

        return true;
    }
}

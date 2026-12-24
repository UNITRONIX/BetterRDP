using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using BetterRDP.Core.Connector;

namespace BetterRDP.Connector;

public static class AgentAuthHeaders
{
    public const string DeviceHeader = "X-BDRDP-Device";
    public const string TimestampHeader = "X-BDRDP-Timestamp";
    public const string NonceHeader = "X-BDRDP-Nonce";
    public const string SignatureHeader = "X-BDRDP-Signature";

    public static byte[] SignaturePayload(string deviceId, string timestamp, string nonce) =>
        Encoding.UTF8.GetBytes($"BDRDP-Agent-v1\n{deviceId}\n{timestamp}\n{nonce}");

    public static string CreateSignature(HostIdentity identity, string deviceId, string timestamp, string nonce) =>
        Convert.ToBase64String(identity.SignDer(SignaturePayload(deviceId, timestamp, nonce)));

    public static void Apply(ClientWebSocketOptions options, string deviceId, HostIdentity identity)
    {
        var timestamp = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
        var nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
        options.SetRequestHeader(DeviceHeader, deviceId);
        options.SetRequestHeader(TimestampHeader, timestamp);
        options.SetRequestHeader(NonceHeader, nonce);
        options.SetRequestHeader(SignatureHeader, CreateSignature(identity, deviceId, timestamp, nonce));
    }
}

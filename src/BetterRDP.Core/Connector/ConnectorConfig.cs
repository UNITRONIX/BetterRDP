namespace BetterRDP.Core.Connector;

public sealed record BetterDeskConnectorConfig(
    string ServerUrl,
    string DeviceId,
    string DeviceName,
    string IdentityKeyPkcs8Base64,
    string FingerprintHex,
    bool Enabled = true,
    int MaxSessions = 4,
    string AllowedAccounts = "")
{
    public byte[] IdentityKeyPkcs8() => Convert.FromBase64String(IdentityKeyPkcs8Base64);
}

public sealed record BetterDeskConnectorStatus(
    bool Paired,
    bool Connected,
    string? DeviceId = null,
    string? FingerprintHex = null,
    string? EngineCapability = null,
    int ActiveSessions = 0,
    string? LastError = null,
    DateTimeOffset? UpdatedAt = null);

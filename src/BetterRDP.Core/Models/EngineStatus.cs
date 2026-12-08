namespace BetterRDP.Core.Models;

public enum EngineCapability
{
    Unknown,
    NotInstalled,
    /// <summary>Engine files are present, but TermService loads stock termsrv.dll (safe for Windows Update).</summary>
    Disabled,
    /// <summary>Another termsrv/RDP wrapper or on-disk patch conflicts with BetterRDP.</summary>
    Conflicted,
    Unsupported,
    Ready
}

public enum EngineHealth
{
    Unknown,
    Unhealthy,
    Degraded,
    Healthy
}

public sealed record EngineStatus(
    EngineCapability Capability,
    string Message,
    string? TermsrvVersion = null,
    EngineHealth Health = EngineHealth.Unknown,
    string? HealthDetail = null,
    bool SessionLimitLifted = false,
    /// <summary>True when ServiceDll matches the captured pre-engine Windows state (or stock termsrv).</summary>
    bool WindowsStateRestored = false,
    EngineCollisionReport? Collision = null,
    /// <summary>SHA-256 / Authenticode summary for the engine page.</summary>
    string? Integrity = null,
    /// <summary>Stable reason for unsupported builds. Not localized.</summary>
    string? ReasonCode = null,
    /// <summary>FileVersion of the installed Program Files engine DLL.</summary>
    string? EngineVersion = null,
    /// <summary>FileVersion / manifest version of the payload Engine folder beside BetterRDP.exe.</summary>
    string? PayloadVersion = null,
    /// <summary>True when payload files differ from the installed engine and an in-app update can apply them.</summary>
    bool UpdateAvailable = false);

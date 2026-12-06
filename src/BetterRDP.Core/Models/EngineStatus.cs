namespace BetterRDP.Core.Models;

public enum EngineCapability
{
    Unknown,
    NotInstalled,
    Ready
}

public sealed record EngineStatus(EngineCapability Capability, string Message);

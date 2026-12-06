namespace BetterRDP.Core.Models;

public sealed record HostSession(
    int SessionId,
    string UserName,
    string? Domain,
    SessionConnectState State,
    SessionProtocol Protocol,
    string? ClientName,
    string? ClientAddress,
    string? WindowStation,
    bool IsCurrent);

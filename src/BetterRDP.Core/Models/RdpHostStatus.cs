namespace BetterRDP.Core.Models;

public sealed record RdpHostStatus(
    string HostName,
    IReadOnlyList<string> IPv4Addresses,
    bool RemoteDesktopEnabled,
    bool TermServiceRunning,
    bool NlaRequired,
    int Port,
    bool Listening,
    bool? FirewallAllowsPort);

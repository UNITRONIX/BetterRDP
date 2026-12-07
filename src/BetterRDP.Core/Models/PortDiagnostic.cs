namespace BetterRDP.Core.Models;

public sealed record PortDiagnostic(
    int Port,
    bool RemoteDesktopEnabled,
    bool TermServiceRunning,
    bool TcpListenerPresent,
    bool LoopbackConnectOk,
    bool? FirewallAllowsPort,
    bool NlaRequired,
    string Summary);

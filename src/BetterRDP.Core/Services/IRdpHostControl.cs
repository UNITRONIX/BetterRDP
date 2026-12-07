using BetterRDP.Core.Models;

namespace BetterRDP.Core.Services;

public interface IRdpHostControl
{
    /// <summary>Allow Remote Desktop connections (registry). Does not change firewall rules.</summary>
    Task EnableRemoteDesktopAsync(CancellationToken cancellationToken);

    /// <summary>Deny Remote Desktop connections (registry). Does not stop TermService or remove firewall rules.</summary>
    Task DisableRemoteDesktopAsync(CancellationToken cancellationToken);

    Task SetNlaRequiredAsync(bool required, CancellationToken cancellationToken);

    /// <summary>Starts TermService when it is stopped. Does not restart a running service.</summary>
    Task StartTermServiceAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Ensures an inbound TCP allow rule for the current listener port exists and is enabled.
    /// Re-enables a disabled BetterRDP rule and updates its local port when needed.
    /// </summary>
    Task EnsureFirewallAllowsPortAsync(CancellationToken cancellationToken);

    Task<PortDiagnostic> DiagnoseAsync(CancellationToken cancellationToken);
}

using BetterRDP.Core.Models;
using BetterRDP.Core.Services;

namespace BetterRDP.WindowsHost.Rdp;

public sealed class WindowsRdpHostControl : IRdpHostControl
{
    public Task EnableRemoteDesktopAsync(CancellationToken cancellationToken)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            WindowsRdpStatus.WriteDword(WindowsRdpStatus.TerminalServerKey, "fDenyTSConnections", 0);
            TermService.EnsureRunning();
        }, cancellationToken);

    public Task DisableRemoteDesktopAsync(CancellationToken cancellationToken)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            WindowsRdpStatus.WriteDword(WindowsRdpStatus.TerminalServerKey, "fDenyTSConnections", 1);
        }, cancellationToken);

    public Task SetNlaRequiredAsync(bool required, CancellationToken cancellationToken)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            WindowsRdpStatus.WriteDword(
                WindowsRdpStatus.RdpTcpKey,
                "UserAuthentication",
                required ? 1 : 0);
        }, cancellationToken);

    public Task StartTermServiceAsync(CancellationToken cancellationToken)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            TermService.EnsureRunning();
        }, cancellationToken);

    public Task EnsureFirewallAllowsPortAsync(CancellationToken cancellationToken)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var port = WindowsRdpStatus.ReadListenerPort();
            FirewallRules.EnsureInboundTcpAllow(port);
        }, cancellationToken);

    public Task<PortDiagnostic> DiagnoseAsync(CancellationToken cancellationToken)
        => Task.Run(() => BuildDiagnostic(cancellationToken), cancellationToken);

    private static PortDiagnostic BuildDiagnostic(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var port = WindowsRdpStatus.ReadListenerPort();
        var enabled = WindowsRdpStatus.IsRemoteDesktopEnabled();
        var running = TermService.IsRunning();
        var listener = WindowsRdpStatus.HasTcpListener(port);
        var loopback = WindowsRdpStatus.ProbeLoopback(port);
        var firewall = FirewallRules.AllowsInboundTcp(port);
        var nla = WindowsRdpStatus.IsNlaRequired();

        var parts = new List<string>
        {
            enabled ? L.Get("rdp.diag.enabled") : L.Get("rdp.diag.disabled"),
            running ? L.Get("rdp.diag.running") : L.Get("rdp.diag.stopped"),
            listener
                ? L.Format("rdp.diag.listening", ("port", port))
                : L.Format("rdp.diag.nolistener", ("port", port)),
            loopback ? L.Get("rdp.diag.loopbackok") : L.Get("rdp.diag.loopbackfail"),
            firewall switch
            {
                true => L.Get("rdp.diag.firewallallow"),
                false => L.Get("rdp.diag.firewallmissing"),
                _ => L.Get("rdp.diag.firewallunknown")
            },
            nla ? L.Get("rdp.diag.nlarequired") : L.Get("rdp.diag.nladisabled")
        };

        return new PortDiagnostic(
            port,
            enabled,
            running,
            listener,
            loopback,
            firewall,
            nla,
            string.Join(". ", parts) + ".");
    }
}

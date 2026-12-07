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
            enabled ? "Pulpit zdalny włączony" : "Pulpit zdalny wyłączony",
            running ? "TermService działa" : "TermService zatrzymana",
            listener ? $"Nasłuch TCP na {port}" : $"Brak nasłuchu TCP na {port}",
            loopback ? "Połączenie loopback OK" : "Połączenie loopback nieudane",
            firewall switch
            {
                true => "Zapora zezwala na port",
                false => "Brak włączonej reguły zapory dla portu",
                _ => "Stan zapory nieznany"
            },
            nla ? "NLA wymagane" : "NLA wyłączone"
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

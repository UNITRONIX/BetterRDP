using System.ServiceProcess;
using BetterRDP.Core;
using BetterRDP.Core.Services;
using Microsoft.Win32;

namespace BetterRDP.WindowsHost.Rdp;

public sealed class RegistryRdpListenerConfig : IRdpListenerConfig
{
    public Task<int> GetPortAsync(CancellationToken cancellationToken)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var port = WindowsRdpStatus.ReadDword(WindowsRdpStatus.RdpTcpKey, "PortNumber");
            return port is >= 1 and <= 65535 ? port.Value : 3389;
        }, cancellationToken);

    public Task SetPortAsync(int port, CancellationToken cancellationToken)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (port is < 1 or > 65535)
            {
                throw new HostOperationException("Port musi być w zakresie 1-65535.");
            }

            using var key = Registry.LocalMachine.OpenSubKey(WindowsRdpStatus.RdpTcpKey, writable: true)
                ?? throw new HostOperationException("Brak klucza RDP-Tcp. Włącz Pulpit zdalny w systemie.");
            key.SetValue("PortNumber", port, RegistryValueKind.DWord);
        }, cancellationToken);

    public Task RestartListenerAsync(CancellationToken cancellationToken)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            TermService.Restart();
        }, cancellationToken);
}

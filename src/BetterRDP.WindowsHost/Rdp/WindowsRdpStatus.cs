using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using BetterRDP.Core;
using BetterRDP.Core.Models;
using BetterRDP.Core.Services;
using Microsoft.Win32;

namespace BetterRDP.WindowsHost.Rdp;

public sealed class WindowsRdpStatus : IHostRdpStatus
{
    internal const string TerminalServerKey = @"SYSTEM\CurrentControlSet\Control\Terminal Server";
    internal const string RdpTcpKey = @"SYSTEM\CurrentControlSet\Control\Terminal Server\WinStations\RDP-Tcp";

    public Task<RdpHostStatus> GetStatusAsync(CancellationToken cancellationToken)
        => Task.Run(() => Read(cancellationToken), cancellationToken);

    private static RdpHostStatus Read(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var enabled = IsRemoteDesktopEnabled();
        var port = ReadListenerPort();
        var nla = IsNlaRequired();
        var running = TermService.IsRunning();
        var listening = running && ProbeListener(port);
        var firewall = FirewallRules.AllowsInboundTcp(port);
        return new RdpHostStatus(
            Environment.MachineName,
            ListIPv4(),
            enabled,
            running,
            nla,
            port,
            listening,
            firewall);
    }

    internal static int ReadListenerPort()
    {
        return TryReadListenerPort(out var port) ? port : 3389;
    }

    /// <summary>
    /// Reads the configured RDP listener port strictly. A missing key or an
    /// invalid value is a read failure, not a silent switch to 3389.
    /// </summary>
    public static bool TryReadListenerPort(out int port)
    {
        port = 3389;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(RdpTcpKey, writable: false);
            if (key is null) return false;
            var value = key.GetValue("PortNumber");
            if (value is null) return true;
            var raw = value switch
            {
                int intValue => intValue,
                uint uintValue => unchecked((int)uintValue),
                _ => 0
            };
            if (raw is < 1 or > 65535) return false;
            port = raw;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool IsRemoteDesktopEnabled()
        => ReadDword(TerminalServerKey, "fDenyTSConnections") == 0;

    public static bool IsNlaRequired()
    {
        var nlaValue = ReadDword(RdpTcpKey, "UserAuthentication");
        return nlaValue is null || nlaValue != 0;
    }

    public static bool ProbeLoopback(int port) => ProbeListener(port);

    internal static bool HasTcpListener(int port)
    {
        try
        {
            return IPGlobalProperties.GetIPGlobalProperties()
                .GetActiveTcpListeners()
                .Any(endpoint => endpoint.Port == port);
        }
        catch
        {
            return false;
        }
    }

    internal static int? ReadDword(string keyPath, string name)
    {
        using var key = Registry.LocalMachine.OpenSubKey(keyPath, writable: false);
        return key?.GetValue(name) switch
        {
            int value => value,
            uint value => unchecked((int)value),
            _ => null
        };
    }

    internal static void WriteDword(string keyPath, string name, int value)
    {
        using var key = Registry.LocalMachine.OpenSubKey(keyPath, writable: true)
            ?? throw new HostOperationException(
                L.Format("rdp.registry.missing", ("path", keyPath)));
        key.SetValue(name, value, RegistryValueKind.DWord);
    }

    private static IReadOnlyList<string> ListIPv4()
    {
        var addresses = new List<string>();
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (adapter.OperationalStatus != OperationalStatus.Up)
            {
                continue;
            }

            foreach (var unicast in adapter.GetIPProperties().UnicastAddresses)
            {
                if (unicast.Address.AddressFamily != AddressFamily.InterNetwork
                    || IPAddress.IsLoopback(unicast.Address))
                {
                    continue;
                }

                var text = unicast.Address.ToString();
                if (!addresses.Contains(text))
                {
                    addresses.Add(text);
                }
            }
        }

        addresses.Sort(StringComparer.Ordinal);
        return addresses;
    }

    private static bool ProbeListener(int port)
    {
        try
        {
            using var client = new TcpClient();
            using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(400));
            // Observe the connect task fully (including cancel) so abandoned Wait()+Dispose
            // does not surface as TaskScheduler.UnobservedTaskException / SocketError 995.
            client.ConnectAsync(IPAddress.Loopback, port, timeout.Token).AsTask().GetAwaiter().GetResult();
            return client.Connected;
        }
        catch
        {
            return false;
        }
    }
}

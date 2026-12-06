using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using BetterRDP.Core;
using BetterRDP.Core.Models;
using BetterRDP.Core.Services;
using BetterRDP.Core.Sessions;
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
        var enabled = ReadDword(TerminalServerKey, "fDenyTSConnections") == 0;
        var port = ReadDword(RdpTcpKey, "PortNumber") ?? 3389;
        if (port is < 1 or > 65535)
        {
            port = 3389;
        }

        var nlaValue = ReadDword(RdpTcpKey, "UserAuthentication");
        var nla = nlaValue is null || nlaValue != 0;
        var running = TermService.IsRunning();
        var listening = running && ProbeListener(port);
        var firewall = FirewallProbe.AllowsInboundTcp(port);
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
            var connect = client.ConnectAsync(IPAddress.Loopback, port);
            return connect.Wait(TimeSpan.FromMilliseconds(400)) && client.Connected;
        }
        catch
        {
            return false;
        }
    }
}

internal static class FirewallProbe
{
    public static bool? AllowsInboundTcp(int port)
    {
        try
        {
            var type = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
            if (type is null)
            {
                return null;
            }

            dynamic policy = Activator.CreateInstance(type)
                ?? throw new InvalidOperationException("Brak zasad zapory.");
            foreach (dynamic rule in policy.Rules)
            {
                try
                {
                    if (rule.Enabled != true || (int)rule.Protocol != 6 || (int)rule.Direction != 1 || (int)rule.Action != 1)
                    {
                        continue;
                    }

                    string ports = rule.LocalPorts;
                    if (PortList.Contains(ports, port))
                    {
                        return true;
                    }
                }
                catch (HostOperationException)
                {
                    throw;
                }
                catch
                {
                    // Some rules expose properties the COM caller cannot read.
                }
            }

            return false;
        }
        catch (HostOperationException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }
}

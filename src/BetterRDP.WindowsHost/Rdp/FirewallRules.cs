using BetterRDP.Core;
using BetterRDP.Core.Sessions;

namespace BetterRDP.WindowsHost.Rdp;

internal static class FirewallRules
{
    internal const string BetterRdpRuleName = "BetterRDP (TCP-In)";

    private const int TcpProtocol = 6;
    private const int Inbound = 1;
    private const int Allow = 1;

    public static bool? AllowsInboundTcp(int port)
    {
        try
        {
            var policy = OpenPolicy();
            if (policy is null)
            {
                return null;
            }

            foreach (dynamic rule in policy.Rules)
            {
                try
                {
                    if (rule.Enabled != true
                        || (int)rule.Protocol != TcpProtocol
                        || (int)rule.Direction != Inbound
                        || (int)rule.Action != Allow)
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

    /// <summary>
    /// Ensures an enabled inbound TCP allow rule named <see cref="BetterRdpRuleName"/>
    /// for <paramref name="port"/>. Re-enables a disabled matching rule and updates its port.
    /// </summary>
    public static void EnsureInboundTcpAllow(int port)
    {
        if (port is < 1 or > 65535)
        {
            throw new HostOperationException("Port musi być w zakresie 1-65535.");
        }

        var policy = OpenPolicy()
            ?? throw new HostOperationException("Nie udało się otworzyć zasad zapory Windows.");

        try
        {
            dynamic? existing = FindBetterRdpRule(policy);
            if (existing is not null)
            {
                existing.Protocol = TcpProtocol;
                existing.Direction = Inbound;
                existing.Action = Allow;
                existing.LocalPorts = port.ToString();
                existing.Enabled = true;
                return;
            }

            var ruleType = Type.GetTypeFromProgID("HNetCfg.FwRule")
                ?? throw new HostOperationException("Brak typu HNetCfg.FwRule.");
            dynamic rule = Activator.CreateInstance(ruleType)
                ?? throw new HostOperationException("Nie udało się utworzyć reguły zapory.");
            rule.Name = BetterRdpRuleName;
            rule.Description = "Inbound TCP allow for the BetterRDP listener port.";
            rule.Protocol = TcpProtocol;
            rule.Direction = Inbound;
            rule.Action = Allow;
            rule.LocalPorts = port.ToString();
            rule.Enabled = true;
            rule.Profiles = int.MaxValue; // all profiles
            policy.Rules.Add(rule);
        }
        catch (HostOperationException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new HostOperationException(
                $"Nie udało się zapewnić reguły zapory dla portu {port}.",
                exception);
        }
    }

    private static dynamic? OpenPolicy()
    {
        var type = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
        if (type is null)
        {
            return null;
        }

        return Activator.CreateInstance(type);
    }

    private static dynamic? FindBetterRdpRule(dynamic policy)
    {
        foreach (dynamic rule in policy.Rules)
        {
            try
            {
                string? name = rule.Name;
                if (string.Equals(name, BetterRdpRuleName, StringComparison.OrdinalIgnoreCase))
                {
                    return rule;
                }
            }
            catch
            {
                // Skip unreadable rules.
            }
        }

        return null;
    }
}

namespace BetterRDP.Core.Sessions;

public static class PortList
{
    public static bool Contains(string? localPorts, int port)
    {
        if (string.IsNullOrWhiteSpace(localPorts) || port is < 1 or > 65535)
        {
            return false;
        }

        foreach (var part in localPorts.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (int.TryParse(part, out var single) && single == port)
            {
                return true;
            }

            var dash = part.IndexOf('-');
            if (dash <= 0)
            {
                continue;
            }

            if (int.TryParse(part[..dash], out var start)
                && int.TryParse(part[(dash + 1)..], out var end)
                && port >= Math.Min(start, end)
                && port <= Math.Max(start, end))
            {
                return true;
            }
        }

        return false;
    }
}

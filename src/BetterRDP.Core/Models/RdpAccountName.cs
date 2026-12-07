namespace BetterRDP.Core.Models;

public static class RdpAccountName
{
    /// <summary>
    /// True for DOMENA\konto or UPN forms that are not the local machine SAM account.
    /// </summary>
    public static bool LooksLikeForeignDomain(string account, string? machineName = null)
    {
        var value = (account ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            return false;
        }

        if (value.Contains('@', StringComparison.Ordinal))
        {
            return true;
        }

        var slash = value.LastIndexOf('\\');
        if (slash <= 0)
        {
            return false;
        }

        var domain = value[..slash];
        var machine = machineName ?? Environment.MachineName;
        return !string.Equals(domain, machine, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(domain, ".", StringComparison.Ordinal);
    }
}

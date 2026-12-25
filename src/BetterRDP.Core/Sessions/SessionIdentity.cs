namespace BetterRDP.Core.Sessions;

/// <summary>
/// Compares Windows account names as an operator writes them in a policy list with the name
/// WTS reports for a session. A bare name matches that account in any domain the host can show.
/// </summary>
public static class SessionIdentity
{
    public static bool Matches(string? listed, string? userName, string? domain)
    {
        var wanted = Trim(listed);
        var user = Trim(userName);
        if (wanted.Length == 0 || user.Length == 0)
        {
            return false;
        }

        var wantedDomain = Split(wanted, out var wantedUser);
        var actualDomain = Trim(domain);

        if (!string.Equals(wantedUser, user, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return wantedDomain.Length == 0
            || actualDomain.Length == 0
            || IsMachineAlias(wantedDomain)
            || string.Equals(wantedDomain, actualDomain, StringComparison.OrdinalIgnoreCase)
            // An operator who pastes a user principal name gets the DNS suffix, while WTS reports the
            // NetBIOS name of the same domain.
            || string.Equals(RootLabel(wantedDomain), actualDomain, StringComparison.OrdinalIgnoreCase);
    }

    public static string Normalize(string? value)
    {
        var text = Trim(value);
        if (text.Length == 0)
        {
            return "";
        }

        var domain = Split(text, out var user);
        return domain.Length == 0 || IsMachineAlias(domain)
            ? user
            : $"{RootLabel(domain).ToUpperInvariant()}\\{user.ToLowerInvariant()}";
    }

    private static string Split(string value, out string user)
    {
        var separator = value.LastIndexOf('\\');
        if (separator >= 0)
        {
            var tail = value[(separator + 1)..];
            var at = tail.IndexOf('@');
            user = at >= 0 ? tail[..at] : tail;
            return value[..separator];
        }

        // A user principal name carries the domain on the other side of the separator.
        var upn = value.IndexOf('@');
        if (upn >= 0)
        {
            user = value[..upn];
            return value[(upn + 1)..];
        }

        user = value;
        return "";
    }

    private static bool IsMachineAlias(string domain)
        => domain.Equals(".", StringComparison.OrdinalIgnoreCase)
           || domain.Equals("$", StringComparison.OrdinalIgnoreCase)
           || domain.Equals("NT AUTHORITY", StringComparison.OrdinalIgnoreCase);

    private static string RootLabel(string host)
    {
        var dot = host.IndexOf('.');
        return dot < 0 ? host : host[..dot];
    }

    private static string Trim(string? value) => (value ?? string.Empty).Trim();
}

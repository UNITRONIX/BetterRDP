namespace BetterRDP.Core.Models;

/// <summary>
/// Turns local account flags into the short labels shown on the Users list.
/// Pure logic so it can be tested without Windows APIs. Password lines only repeat facts
/// confirmed by NetAPI; anything else is labeled unavailable so the UI never implies
/// that an account has no password.
/// </summary>
public static class RdpUserStatus
{
    public static string Unavailable => L.Get("users.state.unavailable");

    public static string DisplayName(string accountName)
    {
        if (string.IsNullOrWhiteSpace(accountName))
        {
            return string.Empty;
        }

        var value = accountName.Trim();
        var slash = value.LastIndexOf('\\');
        return slash >= 0 ? value[(slash + 1)..] : value;
    }

    public static string Initials(string accountName)
    {
        var name = DisplayName(accountName);
        if (name.Length == 0)
        {
            return "?";
        }

        var parts = name.Split(['.', '-', '_', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length >= 2)
        {
            return string.Concat(char.ToUpperInvariant(parts[0][0]), char.ToUpperInvariant(parts[1][0]));
        }

        return name.Length == 1
            ? char.ToUpperInvariant(name[0]).ToString()
            : string.Concat(char.ToUpperInvariant(name[0]), char.ToLowerInvariant(name[1]));
    }

    public static string RoleText(RdpAccessLevel level) => level switch
    {
        RdpAccessLevel.Administrator => L.Get("users.role.administrator"),
        _ => L.Get("users.role.user")
    };

    public static string RoleDescription(RdpAccessLevel level) => level switch
    {
        RdpAccessLevel.Administrator => L.Get("users.role.administrator.description"),
        _ => L.Get("users.role.user.description")
    };

    public static bool MatchesQuery(RdpUser user, string? query)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (string.IsNullOrWhiteSpace(query))
        {
            return true;
        }

        var needle = query.Trim();
        return user.AccountName.Contains(needle, StringComparison.CurrentCultureIgnoreCase)
            || user.DisplayName.Contains(needle, StringComparison.CurrentCultureIgnoreCase)
            || user.RoleText.Contains(needle, StringComparison.CurrentCultureIgnoreCase);
    }

    public static IReadOnlyList<RdpUser> Filter(IEnumerable<RdpUser> users, string? query)
    {
        ArgumentNullException.ThrowIfNull(users);
        return users
            .Where(user => MatchesQuery(user, query))
            .OrderBy(user => user.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(user => user.AccountName, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }

    public static string StateText(RdpUser user)
    {
        if (!user.IsLocal)
        {
            return L.Get("users.state.domain");
        }

        if (user.IsLockedOut)
        {
            return L.Get("users.state.locked");
        }

        if (!user.IsStatusKnown)
        {
            return Unavailable;
        }

        return user.IsEnabled ? L.Get("users.state.enabled") : L.Get("users.state.disabled");
    }

    public static string PasswordText(RdpUser user)
    {
        if (!user.IsLocal || !user.IsStatusKnown)
        {
            return Unavailable;
        }

        // Prefer UF_DONT_EXPIRE_PASSWD over UF_PASSWORD_EXPIRED (same rule as host Describe).
        if (user.PasswordNeverExpires)
        {
            return L.Get("users.password.never");
        }

        if (user.PasswordExpired)
        {
            return L.Get("users.password.expired");
        }

        // NetAPI does not expose „password is set” / remaining days — leave it explicit.
        return Unavailable;
    }

    public static string StatusHint(RdpUser user)
    {
        if (!user.IsLocal)
        {
            return L.Format(
                "users.hint.domain",
                ("role", RoleText(user.AccessLevel)),
                ("password", Unavailable));
        }

        if (!user.IsStatusKnown)
        {
            return Unavailable;
        }

        return L.Format(
            "users.hint.local",
            ("role", RoleText(user.AccessLevel)),
            ("state", StateText(user)),
            ("password", PasswordText(user)));
    }

    public static string WarningText(RdpUser user)
    {
        if (!user.IsStatusKnown || !user.IsLocal)
        {
            return string.Empty;
        }

        var warnings = new List<string>(3);
        if (!user.IsEnabled)
        {
            warnings.Add(L.Get("users.warning.disabled"));
        }

        if (user.IsLockedOut)
        {
            warnings.Add(L.Get("users.warning.locked"));
        }

        if (user.PasswordExpired && !user.PasswordNeverExpires)
        {
            warnings.Add(L.Get("users.warning.expired"));
        }

        return string.Join(" ", warnings);
    }
}

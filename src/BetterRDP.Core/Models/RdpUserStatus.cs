namespace BetterRDP.Core.Models;

/// <summary>
/// Turns local account flags into the short Polish labels shown on the Użytkownicy list.
/// Pure logic so it can be tested without Windows APIs. Password lines only repeat facts
/// confirmed by NetAPI; anything else is labeled „Niedostępny” so the UI never implies
/// that an account has no password.
/// </summary>
public static class RdpUserStatus
{
    public const string Unavailable = "Niedostępny";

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
        RdpAccessLevel.Administrator => "Administrator",
        _ => "Użytkownik"
    };

    public static string RoleDescription(RdpAccessLevel level) => level switch
    {
        RdpAccessLevel.Administrator =>
            "Pełne uprawnienia lokalne (grupa Administratorzy) oraz dostęp przez Pulpit zdalny.",
        _ =>
            "Dostęp przez Pulpit zdalny bez lokalnych uprawnień administratora."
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
            return "Konto domenowe";
        }

        if (user.IsLockedOut)
        {
            return "Zablokowane";
        }

        if (!user.IsStatusKnown)
        {
            return Unavailable;
        }

        return user.IsEnabled ? "Włączone" : "Wyłączone";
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
            return "hasło nigdy nie wygasa";
        }

        if (user.PasswordExpired)
        {
            return "hasło wygasło";
        }

        // NetAPI does not expose „password is set” / remaining days — leave it explicit.
        return Unavailable;
    }

    public static string StatusHint(RdpUser user)
    {
        if (!user.IsLocal)
        {
            return $"{RoleText(user.AccessLevel)} · konto domenowe · hasło: {Unavailable}";
        }

        if (!user.IsStatusKnown)
        {
            return Unavailable;
        }

        return $"{RoleText(user.AccessLevel)} · {StateText(user)} · hasło: {PasswordText(user)}";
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
            warnings.Add("Konto wyłączone — logowanie pulpitu zdalnego się nie powiedzie.");
        }

        if (user.IsLockedOut)
        {
            warnings.Add("Konto zablokowane — odblokuj je w Zarządzaniu komputerem.");
        }

        if (user.PasswordExpired && !user.PasswordNeverExpires)
        {
            warnings.Add("Hasło wygasło — użytkownik musi je zmienić przed logowaniem.");
        }

        return string.Join(" ", warnings);
    }
}

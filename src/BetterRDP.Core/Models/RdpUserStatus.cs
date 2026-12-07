namespace BetterRDP.Core.Models;

/// <summary>
/// Turns local account flags into the short Polish labels shown on the Użytkownicy list.
/// Pure logic so it can be tested without Windows APIs.
/// </summary>
public static class RdpUserStatus
{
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
            return "Status niedostępny";
        }

        return user.IsEnabled ? "Włączone" : "Wyłączone";
    }

    public static string StatusHint(RdpUser user)
    {
        if (!user.IsLocal)
        {
            return "Konto domenowe — cechy konta lokalnego niedostępne";
        }

        if (!user.IsStatusKnown)
        {
            return "Nie można odczytać flag konta lokalnego na tym komputerze";
        }

        var parts = new List<string>(3) { StateText(user) };
        if (user.PasswordExpired)
        {
            parts.Add("hasło wygasło");
        }
        else if (user.PasswordNeverExpires)
        {
            parts.Add("hasło nigdy nie wygasa");
        }

        return string.Join(" · ", parts);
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

        if (user.PasswordExpired)
        {
            warnings.Add("Hasło wygasło — użytkownik musi je zmienić przed logowaniem.");
        }

        return string.Join(" ", warnings);
    }
}

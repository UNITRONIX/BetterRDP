namespace BetterRDP.Core.Models;

/// <summary>
/// A member of the Remote Desktop Users group. <see cref="IsLocal"/> is false for
/// domain accounts, where local account flags cannot be read. <see cref="IsStatusKnown"/>
/// is false for nested group entries and other objects that are not local user accounts.
/// </summary>
public sealed record RdpUser(
    string AccountName,
    bool IsLocal = true,
    bool IsEnabled = true,
    bool IsLockedOut = false,
    bool PasswordExpired = false,
    bool PasswordNeverExpires = false,
    bool IsStatusKnown = true)
{
    public bool CanManagePassword => IsLocal;

    public string StateText => RdpUserStatus.StateText(this);

    public string StatusHint => RdpUserStatus.StatusHint(this);

    public string WarningText => RdpUserStatus.WarningText(this);

    public bool HasWarnings => WarningText.Length > 0;
}

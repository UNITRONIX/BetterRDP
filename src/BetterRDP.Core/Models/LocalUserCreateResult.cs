namespace BetterRDP.Core.Models;

/// <summary>
/// Outcome of creating a local account and granting Remote Desktop access.
/// When the account is created but group membership fails, <see cref="AccountCreated"/>
/// is true and <see cref="ErrorMessage"/> describes the group step so the UI can retry grant only.
/// </summary>
public sealed record LocalUserCreateResult(
    string AccountName,
    bool AccountCreated,
    bool RdpGroupGranted,
    bool? AdminGroupGranted,
    string? ErrorMessage)
{
    public bool Succeeded => AccountCreated && RdpGroupGranted && ErrorMessage is null
        && (AdminGroupGranted is null or true);
}

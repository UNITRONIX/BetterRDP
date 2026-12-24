using BetterRDP.Core.Models;

namespace BetterRDP.Core.Services;

public interface IRdpUserDirectory
{
    Task<string> GetGroupNameAsync(CancellationToken cancellationToken);

    /// <summary>True when the current process can manage local accounts and groups.</summary>
    Task<bool> CanManageAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<RdpUser>> GetMembersAsync(CancellationToken cancellationToken);

    Task AddMemberAsync(string userName, CancellationToken cancellationToken);

    /// <summary>Removes the account from the RDP group only; the Windows account stays.</summary>
    Task RemoveMemberAsync(string userName, CancellationToken cancellationToken);

    /// <summary>Checks whether the account exists and is already an RDP group member.</summary>
    Task<RdpAccountLookup> LookupAccountAsync(string userName, CancellationToken cancellationToken);

    /// <summary>
    /// Creates a local account, sets its password, grants RDP, and applies the access level.
    /// On partial success (account created, group grant failed) returns both outcomes without throwing.
    /// </summary>
    Task<LocalUserCreateResult> CreateLocalUserAndGrantRdpAsync(
        string userName,
        string password,
        RdpAccessLevel accessLevel,
        CancellationToken cancellationToken);

    /// <summary>Grants an existing local account RDP membership and optional administrator role (retry after partial create).</summary>
    Task GrantRdpAccessAsync(
        string userName,
        RdpAccessLevel accessLevel,
        CancellationToken cancellationToken);

    /// <summary>Sets a new password for an existing local account.</summary>
    Task SetLocalPasswordAsync(string userName, string password, CancellationToken cancellationToken);

    /// <summary>
    /// Changes the access level for a local RDP member. Demoting the last local administrator is rejected.
    /// </summary>
    Task SetAccessLevelAsync(string userName, RdpAccessLevel accessLevel, CancellationToken cancellationToken);

    /// <summary>
    /// Updates local SAM flags: account enabled/disabled and password-never-expires.
    /// Domain accounts are rejected.
    /// </summary>
    Task SetLocalAccountStateAsync(
        string userName,
        bool enabled,
        bool passwordNeverExpires,
        CancellationToken cancellationToken);

    /// <summary>
    /// Deletes a local Windows account. Domain accounts are rejected.
    /// The last local administrator and the current session user cannot be deleted.
    /// </summary>
    Task DeleteLocalUserAsync(string userName, CancellationToken cancellationToken);
}

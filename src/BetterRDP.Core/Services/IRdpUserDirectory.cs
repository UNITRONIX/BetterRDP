using BetterRDP.Core.Models;

namespace BetterRDP.Core.Services;

public interface IRdpUserDirectory
{
    Task<string> GetGroupNameAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<RdpUser>> GetMembersAsync(CancellationToken cancellationToken);

    Task AddMemberAsync(string userName, CancellationToken cancellationToken);

    /// <summary>Removes the account from the group only; the Windows account stays.</summary>
    Task RemoveMemberAsync(string userName, CancellationToken cancellationToken);

    /// <summary>Checks whether the account exists and is already an RDP group member.</summary>
    Task<RdpAccountLookup> LookupAccountAsync(string userName, CancellationToken cancellationToken);

    /// <summary>Creates a local account, sets its password, and adds it to the group.</summary>
    Task CreateLocalUserAndGrantRdpAsync(string userName, string password, CancellationToken cancellationToken);

    /// <summary>Sets a new password for an existing local account.</summary>
    Task SetLocalPasswordAsync(string userName, string password, CancellationToken cancellationToken);
}

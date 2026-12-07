namespace BetterRDP.Core.Models;

/// <summary>
/// Result of checking an account before it is added to the Remote Desktop Users group.
/// </summary>
public enum RdpAccountLookup
{
    /// <summary>No local account with that name exists.</summary>
    NotFound,

    /// <summary>The account exists and is not an RDP group member yet.</summary>
    NotMember,

    /// <summary>The account is already in the Remote Desktop Users group.</summary>
    Member
}

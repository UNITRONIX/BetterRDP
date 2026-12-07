namespace BetterRDP.Core.Models;

/// <summary>
/// Access level for a Remote Desktop Users member on this workstation.
/// <see cref="User"/> can sign in over RDP; <see cref="Administrator"/> is also
/// a member of the local Administrators group.
/// </summary>
public enum RdpAccessLevel
{
    User = 0,
    Administrator = 1
}

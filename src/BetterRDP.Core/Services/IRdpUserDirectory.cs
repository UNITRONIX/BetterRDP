using BetterRDP.Core.Models;

namespace BetterRDP.Core.Services;

public interface IRdpUserDirectory
{
    Task<string> GetGroupNameAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<RdpUser>> GetMembersAsync(CancellationToken cancellationToken);

    Task AddMemberAsync(string userName, CancellationToken cancellationToken);
}

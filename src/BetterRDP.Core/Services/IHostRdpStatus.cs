using BetterRDP.Core.Models;

namespace BetterRDP.Core.Services;

public interface IHostRdpStatus
{
    Task<RdpHostStatus> GetStatusAsync(CancellationToken cancellationToken);
}

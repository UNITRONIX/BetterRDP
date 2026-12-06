using BetterRDP.Core.Models;

namespace BetterRDP.Core.Services;

public interface ISessionHostEngine
{
    Task<EngineStatus> GetStatusAsync(CancellationToken cancellationToken);
}

using BetterRDP.Core.Models;
using BetterRDP.Core.Services;

namespace BetterRDP.WindowsHost.Engine;

public sealed class StubSessionHostEngine : ISessionHostEngine
{
    public Task<EngineStatus> GetStatusAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new EngineStatus(
            EngineCapability.NotInstalled,
            "Jednoczesne sesje wymagają silnika BetterRDP. Ten komponent nie jest zainstalowany."));
    }
}

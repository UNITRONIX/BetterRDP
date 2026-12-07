using BetterRDP.Core.Models;

namespace BetterRDP.Core.Services;

public interface ISessionHostEngine
{
    Task<EngineStatus> GetStatusAsync(CancellationToken cancellationToken);

    Task InstallAsync(CancellationToken cancellationToken);

    Task UninstallAsync(CancellationToken cancellationToken);

    /// <summary>Point TermService at the BetterRDP wrapper (lifts the single-session limit). Files must already be installed.</summary>
    Task EnableAsync(CancellationToken cancellationToken);

    /// <summary>Restore stock termsrv.dll as ServiceDll without deleting engine files — safe before Windows Update.</summary>
    Task DisableAsync(CancellationToken cancellationToken);
}

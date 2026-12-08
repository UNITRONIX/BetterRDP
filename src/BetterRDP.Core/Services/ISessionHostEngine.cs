using BetterRDP.Core.Models;

namespace BetterRDP.Core.Services;

public interface ISessionHostEngine
{
    Task<EngineStatus> GetStatusAsync(CancellationToken cancellationToken);

    Task InstallAsync(CancellationToken cancellationToken);

    Task UninstallAsync(CancellationToken cancellationToken);

    /// <summary>Point TermService at the BetterRDP wrapper (lifts the single-session limit). Files must already be installed.</summary>
    Task EnableAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Restore the captured pre-engine Windows TermService ServiceDll (stock termsrv) without deleting engine files.
    /// Verifies ServiceDll and that TermService is running — safe before Windows Update.
    /// </summary>
    Task DisableAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Refresh Program Files engine files from the payload beside BetterRDP.exe.
    /// When ServiceDll already points at the engine, restarts TermService so the new image loads.
    /// </summary>
    Task UpdateAsync(CancellationToken cancellationToken);
}

using BetterRDP.Core.Services;

namespace BetterRDP.Connector;

public sealed class DisconnectedSessionCleanupWorker : BackgroundService
{
    private static readonly TimeSpan SweepInterval = TimeSpan.FromMinutes(1);
    private readonly DisconnectedSessionCleanup _cleanup;
    private readonly IAppLog _log;

    public DisconnectedSessionCleanupWorker(DisconnectedSessionCleanup cleanup, IAppLog log)
    {
        _cleanup = cleanup;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(SweepInterval);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await _cleanup.SweepAsync(DateTimeOffset.UtcNow, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                _log.Error(nameof(DisconnectedSessionCleanupWorker), "Session cleanup sweep failed: " + exception.Message, exception);
            }

            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken))
                {
                    return;
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}

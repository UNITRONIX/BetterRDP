using BetterRDP.Core.Services;
using BetterRDP.WindowsHost.Rdp;
using BetterRDP.WindowsHost.Settings;

namespace BetterRDP.Service;

/// <summary>
/// Session-0 worker. It keeps TermService running and exits only when SCM stops it.
/// </summary>
internal sealed class RdpKeepAliveWorker : BackgroundService
{
    private readonly IAppLog _log;

    public RdpKeepAliveWorker(IAppLog log) => _log = log;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _log.Info(nameof(RdpKeepAliveWorker), "Background service started.");
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                RdpListenerKeepAlive.EnsureRunning();
            }
            catch (Exception exception)
            {
                _log.Error(nameof(RdpKeepAliveWorker), exception.Message, exception);
            }

            try
            {
                await Task.Delay(BetterRdpBackgroundService.KeepAliveInterval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }

        _log.Info(nameof(RdpKeepAliveWorker), "Background service stopping.");
    }
}

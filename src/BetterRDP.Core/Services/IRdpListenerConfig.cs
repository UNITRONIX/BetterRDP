namespace BetterRDP.Core.Services;

public interface IRdpListenerConfig
{
    Task<int> GetPortAsync(CancellationToken cancellationToken);

    Task SetPortAsync(int port, CancellationToken cancellationToken);

    Task RestartListenerAsync(CancellationToken cancellationToken);
}

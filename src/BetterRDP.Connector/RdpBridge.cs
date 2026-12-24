namespace BetterRDP.Connector;

public sealed record RdpBridgeOpenRequest(
    string Username,
    string Password,
    int Width,
    int Height,
    int RdpPort);

public sealed class RdpBridgeException : Exception
{
    public string Code { get; }

    public RdpBridgeException(string code, string message, Exception? inner = null)
        : base(message, inner)
    {
        Code = code;
    }
}

public interface IRdpBridge
{
    Task<IRdpBridgeSession> OpenAsync(RdpBridgeOpenRequest request, CancellationToken cancellationToken);
}

public interface IRdpBridgeSession : IAsyncDisposable
{
    int Width { get; }
    int Height { get; }

    event Action<byte[]>? VideoFrame;

    Task SendInputAsync(byte[] inputJson, CancellationToken cancellationToken);

    Task DisconnectAsync();
}

/// <summary>
/// Temporary bridge used until the native RDP client component is wired in.
/// It fails closed instead of pretending a session exists.
/// </summary>
public sealed class UnavailableRdpBridge : IRdpBridge
{
    public Task<IRdpBridgeSession> OpenAsync(RdpBridgeOpenRequest request, CancellationToken cancellationToken)
    {
        throw new RdpBridgeException(
            BetterRDP.Core.Connector.ConnectorErrorCodes.RdpUnavailable,
            "Local RDP bridge is not installed yet.");
    }
}

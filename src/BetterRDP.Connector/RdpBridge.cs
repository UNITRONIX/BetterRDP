namespace BetterRDP.Connector;

public sealed record RdpBridgeOpenRequest(
    string Username,
    string Password,
    int Width,
    int Height,
    int RdpPort,
    string DeviceId = "",
    string AllowedAccounts = "");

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

    /// <summary>Raised with an error code when the RDP connection ends unexpectedly.</summary>
    event Action<string>? Closed;

    /// <summary>Starts the RDP reader/input actor. VideoFrame may only fire after this call.</summary>
    Task StartAsync(CancellationToken cancellationToken);

    Task SendInputAsync(byte[] inputJson, CancellationToken cancellationToken);

    Task DisconnectAsync();
}

/// <summary>
/// Fail-closed bridge used in tests or when the native RDP client is disabled.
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

using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using BetterRDP.Core.Connector;
using BetterRDP.Core.Services;
using BetterRDP.WindowsHost.Rdp;

namespace BetterRDP.Connector;

public sealed class ConnectorWorker : BackgroundService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan InitialReconnectDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan MaxReconnectDelay = TimeSpan.FromSeconds(30);

    private readonly ConnectorConfigStore _configStore;
    private readonly ConnectorStatusStore _statusStore;
    private readonly IRdpBridge _bridge;
    private readonly IAppLog _log;
    private readonly Dictionary<uint, ConnectorSession> _sessions = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    private ClientWebSocket? _socket;
    private BetterDeskConnectorConfig? _config;
    private HostIdentity? _identity;

    public ConnectorWorker(
        ConnectorConfigStore configStore,
        ConnectorStatusStore statusStore,
        IRdpBridge bridge,
        IAppLog log)
    {
        _configStore = configStore;
        _statusStore = statusStore;
        _bridge = bridge;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _log.Info(nameof(ConnectorWorker), "BetterRDP connector started.");
        var delay = InitialReconnectDelay;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                _config = _configStore.Load();
                if (_config is null || !_config.Enabled)
                {
                    _statusStore.Write(new BetterDeskConnectorStatus(Paired: _config is not null, Connected: false));
                    await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                    continue;
                }

                _identity = HostIdentity.ImportPkcs8(_config.IdentityKeyPkcs8());
                if (!string.Equals(_identity.FingerprintHex, _config.FingerprintHex, StringComparison.OrdinalIgnoreCase))
                {
                    _log.Error(nameof(ConnectorWorker), "Stored identity fingerprint does not match the configured value.");
                    _statusStore.Write(new BetterDeskConnectorStatus(true, false, _config.DeviceId,
                        _identity.FingerprintHex, LastError: "fingerprint_mismatch"));
                    await Task.Delay(MaxReconnectDelay, stoppingToken);
                    continue;
                }

                await RunConnectionAsync(_config, _identity, stoppingToken);
                delay = InitialReconnectDelay;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _log.Error(nameof(ConnectorWorker), "Connector connection failed: " + exception.Message, exception);
                if (_config is not null)
                {
                    _statusStore.Write(new BetterDeskConnectorStatus(
                        true, false, _config.DeviceId, _config.FingerprintHex,
                        ActiveSessions: 0, LastError: exception.Message));
                }
                try
                {
                    await Task.Delay(delay, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, MaxReconnectDelay.TotalSeconds));
            }
            finally
            {
                await CloseSessionsAsync(notify: false);
                _socket?.Dispose();
                _socket = null;
            }
        }
        _log.Info(nameof(ConnectorWorker), "BetterRDP connector stopping.");
    }

    private async Task RunConnectionAsync(BetterDeskConnectorConfig config, HostIdentity identity, CancellationToken stoppingToken)
    {
        using var socket = new ClientWebSocket();
        socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
        AgentAuthHeaders.Apply(socket.Options, config.DeviceId, identity);

        var uri = ConnectorEndpoints.ResolveWebSocket(config.ServerUrl, "/ws/betterrdp/agent");
        _log.Info(nameof(ConnectorWorker), $"Connecting to {uri.Host}{uri.AbsolutePath} as {config.DeviceId}.");
        await socket.ConnectAsync(uri, stoppingToken);
        _socket = socket;
        _statusStore.Write(new BetterDeskConnectorStatus(true, true, config.DeviceId, identity.FingerprintHex));
        _log.Info(nameof(ConnectorWorker), "Connected to BetterDesk.");

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        while (!stoppingToken.IsCancellationRequested && socket.State == WebSocketState.Open)
        {
            var message = await ReceiveMessageAsync(socket, stoppingToken);
            if (message is null) break;

            if (message.Value.Type == WebSocketMessageType.Text)
            {
                await HandleAgentTextAsync(message.Value.Payload, linked.Token);
            }
            else
            {
                await HandleAgentBinaryAsync(message.Value.Payload, linked.Token);
            }

            _statusStore.Write(new BetterDeskConnectorStatus(
                true, true, config.DeviceId, identity.FingerprintHex,
                ActiveSessions: _sessions.Count));
        }
    }

    private async Task HandleAgentTextAsync(byte[] payload, CancellationToken cancellationToken)
    {
        string? type;
        JsonElement root;
        try
        {
            using var document = JsonDocument.Parse(payload);
            root = document.RootElement.Clone();
            type = root.TryGetProperty("type", out var t) ? t.GetString() : null;
        }
        catch (JsonException)
        {
            return;
        }

        switch (type)
        {
            case "welcome":
                _log.Info(nameof(ConnectorWorker), "Hub welcome received.");
                break;
            case "ping":
                await SendControlAsync(new { type = "pong" }, cancellationToken);
                break;
            case "session_open":
                if (TryReadHandle(root, out var handle) && _identity is not null)
                {
                    if (_config is not null && _sessions.Count >= Math.Max(1, _config.MaxSessions))
                    {
                        await SendControlAsync(new { type = "session_ack", handle, ok = false, error = "session_limit" }, cancellationToken);
                        return;
                    }
                    var session = new ConnectorSession(
                        handle,
                        _identity,
                        _bridge,
                        _log,
                        frame => SendBinaryAsync(frame, cancellationToken),
                        ResolveRdpPort());
                    _sessions[handle] = session;
                    await SendControlAsync(new { type = "session_ack", handle, ok = true }, cancellationToken);
                    _log.Info(nameof(ConnectorWorker), $"Session {handle} opened.");
                }
                break;
            case "session_close":
                if (TryReadHandle(root, out var closeHandle))
                {
                    await CloseSessionAsync(closeHandle, notify: false);
                }
                break;
        }
    }

    private async Task HandleAgentBinaryAsync(byte[] frame, CancellationToken cancellationToken)
    {
        uint handle;
        byte kind;
        byte[] payload;
        try
        {
            (handle, kind, payload) = AgentFrameCodec.Unwrap(frame);
        }
        catch (InvalidDataException)
        {
            return;
        }
        if (!_sessions.TryGetValue(handle, out var session)) return;
        if (kind == AgentFrameCodec.KindText)
        {
            await session.HandleViewerTextAsync(payload, cancellationToken);
        }
        else
        {
            await session.HandleViewerBinaryAsync(payload, cancellationToken);
        }
    }

    private static bool TryReadHandle(JsonElement root, out uint handle)
    {
        handle = 0;
        return root.TryGetProperty("handle", out var element) &&
               element.TryGetUInt32(out handle);
    }

    private int ResolveRdpPort()
    {
        try
        {
            var port = new RegistryRdpListenerConfig()
                .GetPortAsync(CancellationToken.None)
                .GetAwaiter()
                .GetResult();
            if (port is > 0 and < 65536) return port;
        }
        catch
        {
        }
        return 3389;
    }

    private async Task SendControlAsync<T>(T message, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(message, JsonOptions);
        await SendAsync(json, WebSocketMessageType.Text, cancellationToken);
    }

    private Task SendBinaryAsync(byte[] payload, CancellationToken cancellationToken) =>
        SendAsync(payload, WebSocketMessageType.Binary, cancellationToken);

    private async Task SendAsync(byte[] payload, WebSocketMessageType type, CancellationToken cancellationToken)
    {
        var socket = _socket;
        if (socket is null || socket.State != WebSocketState.Open) return;
        await _sendLock.WaitAsync(cancellationToken);
        try
        {
            if (socket.State == WebSocketState.Open)
            {
                await socket.SendAsync(payload, type, endOfMessage: true, cancellationToken);
            }
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private async Task CloseSessionAsync(uint handle, bool notify)
    {
        if (!_sessions.Remove(handle, out var session)) return;
        await session.CloseAsync(keepWindowsSession: true);
        _log.Info(nameof(ConnectorWorker), $"Session {handle} closed.");
        if (notify)
        {
            await SendControlAsync(new { type = "session_closed", handle }, CancellationToken.None);
        }
    }

    private async Task CloseSessionsAsync(bool notify)
    {
        foreach (var handle in _sessions.Keys.ToArray())
        {
            await CloseSessionAsync(handle, notify);
        }
    }

    private static async Task<(WebSocketMessageType Type, byte[] Payload)?> ReceiveMessageAsync(
        ClientWebSocket socket,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[16 * 1024];
        using var stream = new MemoryStream();
        while (true)
        {
            WebSocketReceiveResult result;
            try
            {
                result = await socket.ReceiveAsync(buffer, cancellationToken);
            }
            catch (WebSocketException)
            {
                return null;
            }
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return null;
            }
            stream.Write(buffer, 0, result.Count);
            if (result.EndOfMessage)
            {
                return (result.MessageType, stream.ToArray());
            }
        }
    }
}

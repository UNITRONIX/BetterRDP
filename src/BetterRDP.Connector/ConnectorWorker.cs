using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text.Json;
using BetterRDP.Core.Connector;
using BetterRDP.Core.Services;
using BetterRDP.WindowsHost.Connector;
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
    private readonly ISessionHostEngine _engine;
    private readonly ISessionMonitor _sessionsMonitor;
    private readonly IAppLog _log;
    private readonly object _sessionSync = new();
    private readonly object _statusSync = new();
    private readonly Dictionary<uint, ConnectorSession> _sessions = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    private ClientWebSocket? _socket;
    private BetterDeskConnectorConfig? _config;
    private HostIdentity? _identity;
    private string? _engineCapability;
    private bool _orphansSwept;

    public ConnectorWorker(
        ConnectorConfigStore configStore,
        ConnectorStatusStore statusStore,
        IRdpBridge bridge,
        ISessionHostEngine engine,
        ISessionMonitor sessionsMonitor,
        IAppLog log)
    {
        _configStore = configStore;
        _statusStore = statusStore;
        _bridge = bridge;
        _engine = engine;
        _sessionsMonitor = sessionsMonitor;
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
                    WriteStatus(new BetterDeskConnectorStatus(Paired: _config is not null, Connected: false));
                    await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                    continue;
                }

                HostIdentity identity;
                try
                {
                    var pkcs8 = ConnectorIdentityProtection.UnprotectToPkcs8(_config);
                    identity = HostIdentity.ImportPkcs8(pkcs8);
                    Array.Clear(pkcs8);
                }
                catch (Exception exception) when (exception is CryptographicException or FormatException)
                {
                    _log.Error(nameof(ConnectorWorker), "Stored identity could not be decrypted.");
                    WriteStatus(new BetterDeskConnectorStatus(true, false, _config.DeviceId,
                        _config.FingerprintHex, LastError: "identity_unreadable"));
                    await Task.Delay(MaxReconnectDelay, stoppingToken);
                    continue;
                }
                _identity = identity;
                if (!string.Equals(_identity.FingerprintHex, _config.FingerprintHex, StringComparison.OrdinalIgnoreCase))
                {
                    _log.Error(nameof(ConnectorWorker), "Stored identity fingerprint does not match the configured value.");
                    WriteStatus(new BetterDeskConnectorStatus(true, false, _config.DeviceId,
                        _identity.FingerprintHex, LastError: "fingerprint_mismatch"));
                    await Task.Delay(MaxReconnectDelay, stoppingToken);
                    continue;
                }

                _engineCapability = await ReadEngineCapabilityAsync(stoppingToken);
                if (!_orphansSwept)
                {
                    await SweepOrphanedSessionsAsync(_config, stoppingToken);
                    _orphansSwept = true;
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
                    WriteStatus(new BetterDeskConnectorStatus(
                        true, false, _config.DeviceId, _config.FingerprintHex,
                        _engineCapability, ActiveSessions: 0, LastError: exception.GetType().Name));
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
                await CloseSessionsAsync();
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
        WriteStatus(new BetterDeskConnectorStatus(true, true, config.DeviceId, identity.FingerprintHex, _engineCapability));
        _log.Info(nameof(ConnectorWorker), "Connected to BetterDesk.");

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        while (!stoppingToken.IsCancellationRequested && socket.State == WebSocketState.Open)
        {
            var message = await ReceiveMessageAsync(socket, stoppingToken);
            if (message is null) break;

            if (message.Value.Type == WebSocketMessageType.Text)
            {
                await HandleAgentTextAsync(message.Value.Payload, linked.Token, config, identity);
            }
            else
            {
                HandleAgentBinary(message.Value.Payload);
            }

            WriteStatus(new BetterDeskConnectorStatus(
                true, true, config.DeviceId, identity.FingerprintHex,
                _engineCapability, ActiveSessions: ActiveSessionCount()));
        }
    }

    private async Task HandleAgentTextAsync(
        byte[] payload,
        CancellationToken cancellationToken,
        BetterDeskConnectorConfig config,
        HostIdentity identity)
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
                    OpenSessionResult openResult;
                    ConnectorSession? session = null;
                    lock (_sessionSync)
                    {
                        if (_sessions.Count >= Math.Max(1, config.MaxSessions))
                        {
                            openResult = OpenSessionResult.Limit;
                        }
                        else if (_sessions.ContainsKey(handle))
                        {
                            openResult = OpenSessionResult.Duplicate;
                        }
                        else
                        {
                            session = new ConnectorSession(
                                handle,
                                identity,
                                _bridge,
                                _log,
                                frame => SendBinaryAsync(frame, cancellationToken),
                                ResolveRdpPort(),
                                config.DeviceId,
                                config.AllowedAccounts);
                            _sessions[handle] = session;
                            openResult = OpenSessionResult.Opened;
                        }
                    }

                    if (openResult == OpenSessionResult.Limit)
                    {
                        await SendControlAsync(new { type = "session_ack", handle, ok = false, error = "session_limit" }, cancellationToken);
                        return;
                    }
                    if (openResult == OpenSessionResult.Duplicate)
                        return;

                    await SendControlAsync(new { type = "session_ack", handle, ok = true }, cancellationToken);
                    _log.Info(nameof(ConnectorWorker), $"Session {handle} opened.");
                }
                break;
            case "session_close":
                if (TryReadHandle(root, out var closeHandle))
                {
                    _ = CloseSessionInBackgroundAsync(closeHandle);
                }
                break;
        }
    }

    private void HandleAgentBinary(byte[] frame)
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

        ConnectorSession? session;
        lock (_sessionSync)
        {
            _sessions.TryGetValue(handle, out session);
        }
        if (session is null) return;

        if (kind == AgentFrameCodec.KindText)
            session.EnqueueViewerText(payload);
        else
            session.EnqueueViewerBinary(payload);
    }

    private static bool TryReadHandle(JsonElement root, out uint handle)
    {
        handle = 0;
        return root.TryGetProperty("handle", out var element) &&
               element.TryGetUInt32(out handle);
    }

    private static int ResolveRdpPort()
    {
        return WindowsRdpStatus.TryReadListenerPort(out var port) ? port : 0;
    }

    private async Task<string?> ReadEngineCapabilityAsync(CancellationToken cancellationToken)
    {
        try
        {
            var status = await _engine.GetStatusAsync(cancellationToken);
            return status.Capability.ToString();
        }
        catch (Exception exception)
        {
            _log.Error(nameof(ConnectorWorker), "Engine status check failed: " + exception.Message);
            return null;
        }
    }

    private async Task SweepOrphanedSessionsAsync(BetterDeskConnectorConfig config, CancellationToken cancellationToken)
    {
        try
        {
            var prefix = SessionClientName.DevicePrefix(config.DeviceId);
            var sessions = await _sessionsMonitor.GetSessionsAsync(cancellationToken);
            foreach (var session in sessions)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (session.IsCurrent) continue;
                if (string.IsNullOrWhiteSpace(session.ClientName)) continue;
                if (!session.ClientName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    await _sessionsMonitor.DisconnectAsync(session.SessionId, cancellationToken);
                    _log.Info(nameof(ConnectorWorker), $"Disconnected orphaned Windows session {session.SessionId}.");
                }
                catch (Exception exception)
                {
                    _log.Error(nameof(ConnectorWorker), $"Failed to disconnect orphaned session {session.SessionId}: {exception.Message}");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _log.Error(nameof(ConnectorWorker), "Orphan session sweep failed: " + exception.Message);
        }
    }

    private int ActiveSessionCount()
    {
        lock (_sessionSync)
        {
            return _sessions.Count;
        }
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

    private async Task CloseSessionInBackgroundAsync(uint handle)
    {
        ConnectorSession? session;
        lock (_sessionSync)
        {
            _sessions.Remove(handle, out session);
        }
        if (session is null) return;
        try
        {
            await session.CloseAsync(keepWindowsSession: true);
        }
        catch (Exception exception)
        {
            _log.Error(nameof(ConnectorWorker), $"Session {handle} close failed: {exception.GetType().Name}");
        }
        _log.Info(nameof(ConnectorWorker), $"Session {handle} closed.");
        if (_config is not null && _identity is not null)
        {
            WriteStatus(new BetterDeskConnectorStatus(
                true, _socket?.State == WebSocketState.Open, _config.DeviceId, _identity.FingerprintHex,
                _engineCapability, ActiveSessions: ActiveSessionCount()));
        }
    }

    private async Task CloseSessionsAsync()
    {
        List<(uint Handle, ConnectorSession Session)> closing = new();
        lock (_sessionSync)
        {
            foreach (var pair in _sessions)
                closing.Add((pair.Key, pair.Value));
            _sessions.Clear();
        }
        if (closing.Count == 0) return;

        await Task.WhenAll(closing.Select(async item =>
        {
            try
            {
                await item.Session.CloseAsync(keepWindowsSession: true);
            }
            catch (Exception exception)
            {
                _log.Error(nameof(ConnectorWorker), $"Session {item.Handle} close failed: {exception.GetType().Name}");
            }
        }));
    }

    private void WriteStatus(BetterDeskConnectorStatus status)
    {
        lock (_statusSync)
        {
            _statusStore.Write(status);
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

    private enum OpenSessionResult
    {
        Opened,
        Limit,
        Duplicate
    }
}

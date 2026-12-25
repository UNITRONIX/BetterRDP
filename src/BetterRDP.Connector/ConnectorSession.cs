using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using BetterRDP.Core.Connector;
using BetterRDP.Core.Services;

namespace BetterRDP.Connector;

public static class AgentFrameCodec
{
    public const byte KindText = 0;
    public const byte KindBinary = 1;
    public const int HeaderSize = 5;

    public static byte[] Wrap(uint handle, byte kind, ReadOnlySpan<byte> payload)
    {
        var frame = new byte[HeaderSize + payload.Length];
        BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(0, 4), handle);
        frame[4] = kind;
        payload.CopyTo(frame.AsSpan(HeaderSize));
        return frame;
    }

    public static (uint Handle, byte Kind, byte[] Payload) Unwrap(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < HeaderSize)
            throw new InvalidDataException("Agent frame is truncated.");
        var handle = BinaryPrimitives.ReadUInt32BigEndian(frame.Slice(0, 4));
        var kind = frame[4];
        var payload = frame.Slice(HeaderSize).ToArray();
        return (handle, kind, payload);
    }
}

public sealed class ConnectorSession : IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private const int MaxQueuedVideoFrames = 8;

    private readonly uint _handle;
    private readonly HostIdentity _identity;
    private readonly IRdpBridge _bridge;
    private readonly IAppLog _log;
    private readonly Func<byte[], Task> _sendAgentFrame;
    private readonly int _rdpPort;
    private readonly string _deviceId;
    private readonly string _allowedAccounts;
    private readonly CancellationTokenSource _cts = new();
    private readonly Channel<InboundMessage> _inbound = Channel.CreateUnbounded<InboundMessage>(new UnboundedChannelOptions
    {
        SingleReader = true,
        SingleWriter = false
    });
    private readonly object _outboundSync = new();
    private readonly Queue<OutboundItem> _controlQueue = new();
    private readonly LinkedList<VideoItem> _videoQueue = new();
    private readonly SemaphoreSlim _outboundSignal = new(0);
    private readonly object _shutdownSync = new();

    private E2eSession? _secure;
    private IRdpBridgeSession? _rdp;
    private Task? _inboundTask;
    private Task? _outboundTask;
    private Task? _shutdownTask;
    private bool _handshakeComplete;
    private bool _loginInProgress;
    private bool _readySent;
    private volatile bool _closing;
    private bool _disposed;

    public ConnectorSession(
        uint handle,
        HostIdentity identity,
        IRdpBridge bridge,
        IAppLog log,
        Func<byte[], Task> sendAgentFrame,
        int rdpPort,
        string deviceId,
        string allowedAccounts)
    {
        _handle = handle;
        _identity = identity;
        _bridge = bridge;
        _log = log;
        _sendAgentFrame = sendAgentFrame;
        _rdpPort = rdpPort;
        _deviceId = deviceId;
        _allowedAccounts = allowedAccounts;
        _inboundTask = Task.Run(ProcessInboundAsync);
        _outboundTask = Task.Run(WriteOutboundAsync);
    }

    public void EnqueueViewerText(byte[] payload)
    {
        if (_closing) return;
        _inbound.Writer.TryWrite(new InboundMessage(true, payload));
    }

    public void EnqueueViewerBinary(byte[] payload)
    {
        if (_closing) return;
        _inbound.Writer.TryWrite(new InboundMessage(false, payload));
    }

    private async Task ProcessInboundAsync()
    {
        try
        {
            await foreach (var message in _inbound.Reader.ReadAllAsync(_cts.Token))
            {
                if (_closing || _disposed) break;
                if (message.IsText)
                    await HandleViewerTextAsync(message.Payload, _cts.Token);
                else
                    await HandleViewerBinaryAsync(message.Payload, _cts.Token);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            _log.Error(nameof(ConnectorSession), "Session input loop failed: " + exception.GetType().Name);
        }
    }

    private async Task HandleViewerTextAsync(byte[] payload, CancellationToken cancellationToken)
    {
        if (_handshakeComplete)
        {
            await SendStatusEncryptedAsync(
                ConnectorStatusMessage.Error(ConnectorErrorCodes.SessionFailed,
                    ConnectorErrorCodes.GenericMessage(ConnectorErrorCodes.SessionFailed)));
            return;
        }

        E2eHello? hello;
        try
        {
            hello = JsonSerializer.Deserialize<E2eHello>(payload, JsonOptions);
        }
        catch (JsonException)
        {
            hello = null;
        }
        if (hello is null)
        {
            var error = ConnectorStatusMessage.Error(ConnectorErrorCodes.SessionFailed,
                ConnectorErrorCodes.GenericMessage(ConnectorErrorCodes.SessionFailed));
            await SendTextJsonAsync(error);
            return;
        }

        try
        {
            _secure = E2eSession.CreateHostSide(_identity, hello, out var accept);
            _handshakeComplete = true;
            await SendTextJsonAsync(accept);
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException)
        {
            _log.Error(nameof(ConnectorSession), "Host handshake failed: " + exception.GetType().Name);
            var error = ConnectorStatusMessage.Error(ConnectorErrorCodes.SessionFailed,
                ConnectorErrorCodes.GenericMessage(ConnectorErrorCodes.SessionFailed));
            await SendTextJsonAsync(error);
        }
    }

    private async Task HandleViewerBinaryAsync(byte[] payload, CancellationToken cancellationToken)
    {
        if (_secure is null)
        {
            return;
        }

        SecureFrameType type;
        byte[] plaintext;
        try
        {
            (type, plaintext) = _secure.Decrypt(payload);
        }
        catch (CryptographicException exception)
        {
            _log.Error(nameof(ConnectorSession), "Secure frame rejected: " + exception.Message);
            await SendStatusEncryptedAsync(
                ConnectorStatusMessage.Error(ConnectorErrorCodes.SessionFailed,
                    ConnectorErrorCodes.GenericMessage(ConnectorErrorCodes.SessionFailed)));
            return;
        }

        switch (type)
        {
            case SecureFrameType.Control:
                await HandleControlAsync(plaintext, cancellationToken);
                break;
            case SecureFrameType.Input:
                if (_rdp is not null)
                {
                    try
                    {
                        await _rdp.SendInputAsync(plaintext, cancellationToken);
                    }
                    catch (Exception exception)
                    {
                        _log.Error(nameof(ConnectorSession), "Input forwarding failed: " + exception.GetType().Name);
                    }
                }
                break;
            default:
                break;
        }
    }

    private async Task HandleControlAsync(byte[] plaintext, CancellationToken cancellationToken)
    {
        string? messageType = null;
        try
        {
            using var document = JsonDocument.Parse(plaintext);
            if (document.RootElement.TryGetProperty("type", out var typeElement))
            {
                messageType = typeElement.GetString();
            }
            if (messageType != "login" || _rdp is not null || _loginInProgress)
            {
                await SendStatusEncryptedAsync(
                    ConnectorStatusMessage.Error(ConnectorErrorCodes.SessionFailed,
                        ConnectorErrorCodes.GenericMessage(ConnectorErrorCodes.SessionFailed)));
                return;
            }

            var login = _secure!.DeserializeControl<ConnectorLoginRequest>(plaintext);
            await StartRdpSessionAsync(login, cancellationToken);
        }
        catch (JsonException)
        {
            await SendStatusEncryptedAsync(
                ConnectorStatusMessage.Error(ConnectorErrorCodes.SessionFailed,
                    ConnectorErrorCodes.GenericMessage(ConnectorErrorCodes.SessionFailed)));
        }
    }

    private async Task StartRdpSessionAsync(ConnectorLoginRequest login, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(login.Username) || string.IsNullOrEmpty(login.Password))
        {
            await SendStatusEncryptedAsync(ConnectorStatusMessage.Error(
                ConnectorErrorCodes.InvalidCredentials,
                ConnectorErrorCodes.GenericMessage(ConnectorErrorCodes.InvalidCredentials)));
            return;
        }

        var account = ConnectorAccount.Parse(login.Username);
        if (!ConnectorAccessPolicy.IsAllowed(account, _allowedAccounts))
        {
            await SendStatusEncryptedAsync(ConnectorStatusMessage.Error(
                ConnectorErrorCodes.AccountUnavailable,
                ConnectorErrorCodes.GenericMessage(ConnectorErrorCodes.AccountUnavailable)));
            return;
        }

        _loginInProgress = true;
        await SendStatusEncryptedAsync(ConnectorStatusMessage.Starting());
        try
        {
            var request = new RdpBridgeOpenRequest(
                login.Username.Trim(),
                login.Password,
                login.Width > 0 ? login.Width : 1280,
                login.Height > 0 ? login.Height : 720,
                _rdpPort,
                _deviceId,
                _allowedAccounts);
            var session = await _bridge.OpenAsync(request, cancellationToken);
            if (_closing)
            {
                await session.DisposeAsync();
                return;
            }
            session.VideoFrame += OnVideoFrame;
            session.Closed += OnRdpClosed;
            _rdp = session;
            await session.StartAsync(cancellationToken);
        }
        catch (RdpBridgeException exception)
        {
            _loginInProgress = false;
            _log.Error(nameof(ConnectorSession), $"RDP bridge failed ({exception.Code}): {exception.GetType().Name}");
            await SendStatusEncryptedAsync(ConnectorStatusMessage.Error(
                exception.Code,
                ConnectorErrorCodes.GenericMessage(exception.Code)));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            _loginInProgress = false;
            _log.Error(nameof(ConnectorSession), "Unexpected RDP bridge failure: " + exception.GetType().Name);
            await SendStatusEncryptedAsync(ConnectorStatusMessage.Error(
                ConnectorErrorCodes.SessionFailed,
                ConnectorErrorCodes.GenericMessage(ConnectorErrorCodes.SessionFailed)));
        }
    }

    private void OnVideoFrame(byte[] packet)
    {
        if (_secure is null || _closing || _disposed) return;
        if (!_readySent && _rdp is not null)
        {
            _readySent = true;
            EnqueueEncryptedControl(ConnectorStatusMessage.Ready(_rdp.Width, _rdp.Height));
        }

        var keyframe = packet.Length > 1 && (packet[1] & 1) != 0;
        var release = false;
        lock (_outboundSync)
        {
            if (!keyframe && _videoQueue.Count >= MaxQueuedVideoFrames)
            {
                var delta = FindOldestNonKeyframe();
                if (delta is not null) _videoQueue.Remove(delta);
            }
            if (!keyframe && _videoQueue.Count >= MaxQueuedVideoFrames + 2)
                return;
            if (_videoQueue.Count >= MaxQueuedVideoFrames)
            {
                var delta = FindOldestNonKeyframe();
                if (delta is not null) _videoQueue.Remove(delta);
            }
            release = _controlQueue.Count == 0 && _videoQueue.Count == 0;
            _videoQueue.AddLast(new VideoItem(packet, keyframe));
        }
        if (release)
        {
            try { _outboundSignal.Release(); } catch (SemaphoreFullException) { }
        }
    }

    private LinkedListNode<VideoItem>? FindOldestNonKeyframe()
    {
        var node = _videoQueue.First;
        while (node is not null)
        {
            if (!node.Value.Keyframe) return node;
            node = node.Next;
        }
        return null;
    }

    private void OnRdpClosed(string code)
    {
        if (_closing || _disposed) return;
        _log.Error(nameof(ConnectorSession), $"RDP session closed unexpectedly ({code}).");
        EnqueueEncryptedControl(ConnectorStatusMessage.Error(code, ConnectorErrorCodes.GenericMessage(code)));
    }

    private async Task WriteOutboundAsync()
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                await _outboundSignal.WaitAsync(_cts.Token);
                while (!_cts.IsCancellationRequested)
                {
                    OutboundItem? item = null;
                    lock (_outboundSync)
                    {
                        if (_controlQueue.Count > 0)
                            item = _controlQueue.Dequeue();
                        else if (_videoQueue.Count > 0)
                        {
                            var first = _videoQueue.First!.Value;
                            _videoQueue.RemoveFirst();
                            item = new OutboundItem(SecureFrameType.Video, first.Packet);
                        }
                    }
                    if (item is null) break;

                    var secure = _secure;
                    if (secure is null || _closing) continue;
                    try
                    {
                        var encrypted = secure.Encrypt(item.Type, item.Plaintext);
                        await _sendAgentFrame(AgentFrameCodec.Wrap(_handle, AgentFrameCodec.KindBinary, encrypted));
                    }
                    catch (ObjectDisposedException)
                    {
                        return;
                    }
                    catch (Exception exception)
                    {
                        _log.Error(nameof(ConnectorSession), "Outbound frame failed: " + exception.GetType().Name);
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void EnqueueEncryptedControl(ConnectorStatusMessage status)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(status, JsonOptions);
        var release = false;
        lock (_outboundSync)
        {
            release = _controlQueue.Count == 0 && _videoQueue.Count == 0;
            _controlQueue.Enqueue(new OutboundItem(SecureFrameType.Control, json));
        }
        if (release)
        {
            try { _outboundSignal.Release(); } catch (SemaphoreFullException) { }
        }
    }

    private Task SendStatusEncryptedAsync(ConnectorStatusMessage status)
    {
        if (_secure is null) return Task.CompletedTask;
        EnqueueEncryptedControl(status);
        return Task.CompletedTask;
    }

    private Task SendTextJsonAsync<T>(T message)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(message, JsonOptions);
        return _sendAgentFrame(AgentFrameCodec.Wrap(_handle, AgentFrameCodec.KindText, json));
    }

    public Task CloseAsync(bool keepWindowsSession) => ShutdownAsync();

    public async ValueTask DisposeAsync()
    {
        await ShutdownAsync();
    }

    private Task ShutdownAsync()
    {
        lock (_shutdownSync)
        {
            _shutdownTask ??= ShutdownCoreAsync();
            return _shutdownTask;
        }
    }

    private async Task ShutdownCoreAsync()
    {
        if (_disposed) return;
        _closing = true;
        _inbound.Writer.TryComplete();
        _cts.Cancel();
        if (_inboundTask is not null)
        {
            try { await _inboundTask; } catch { }
        }

        var rdp = _rdp;
        if (rdp is not null)
        {
            rdp.VideoFrame -= OnVideoFrame;
            rdp.Closed -= OnRdpClosed;
            try
            {
                await rdp.DisconnectAsync();
            }
            catch (Exception exception)
            {
                _log.Error(nameof(ConnectorSession), "Session disconnect failed: " + exception.GetType().Name);
            }
            try
            {
                await rdp.DisposeAsync();
            }
            catch
            {
            }
        }

        if (_outboundTask is not null)
        {
            try { await _outboundTask; } catch { }
        }
        _disposed = true;
        _secure?.Dispose();
        _cts.Dispose();
        _outboundSignal.Dispose();
    }

    private readonly record struct InboundMessage(bool IsText, byte[] Payload);
    private sealed record OutboundItem(SecureFrameType Type, byte[] Plaintext);
    private readonly record struct VideoItem(byte[] Packet, bool Keyframe);
}

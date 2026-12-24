using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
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

    private readonly uint _handle;
    private readonly HostIdentity _identity;
    private readonly IRdpBridge _bridge;
    private readonly IAppLog _log;
    private readonly Func<byte[], Task> _sendAgentFrame;
    private readonly int _rdpPort;
    private readonly CancellationTokenSource _cts = new();

    private E2eSession? _secure;
    private IRdpBridgeSession? _rdp;
    private bool _handshakeComplete;
    private bool _disposed;

    public ConnectorSession(
        uint handle,
        HostIdentity identity,
        IRdpBridge bridge,
        IAppLog log,
        Func<byte[], Task> sendAgentFrame,
        int rdpPort)
    {
        _handle = handle;
        _identity = identity;
        _bridge = bridge;
        _log = log;
        _sendAgentFrame = sendAgentFrame;
        _rdpPort = rdpPort;
    }

    public async Task HandleViewerTextAsync(byte[] payload, CancellationToken cancellationToken)
    {
        if (_handshakeComplete)
        {
            await SendStatusEncryptedAsync(ConnectorStatusMessage.Error(ConnectorErrorCodes.SessionFailed, "Unexpected plaintext message."), cancellationToken);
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
            var error = ConnectorStatusMessage.Error(ConnectorErrorCodes.SessionFailed, "Invalid handshake message.");
            await SendTextJsonAsync(error, cancellationToken);
            return;
        }

        try
        {
            _secure = E2eSession.CreateHostSide(_identity, hello, out var accept);
            _handshakeComplete = true;
            await SendTextJsonAsync(accept, cancellationToken);
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException)
        {
            _log.Error(nameof(ConnectorSession), "Host handshake failed: " + exception.Message, exception);
            var error = ConnectorStatusMessage.Error(ConnectorErrorCodes.SessionFailed, "Handshake failed.");
            await SendTextJsonAsync(error, cancellationToken);
        }
    }

    public async Task HandleViewerBinaryAsync(byte[] payload, CancellationToken cancellationToken)
    {
        if (_secure is null)
        {
            await SendStatusEncryptedAsync(ConnectorStatusMessage.Error(ConnectorErrorCodes.SessionFailed, "Handshake is not complete."), cancellationToken);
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
            _log.Error(nameof(ConnectorSession), "Secure frame rejected: " + exception.Message, exception);
            await SendStatusEncryptedAsync(ConnectorStatusMessage.Error(ConnectorErrorCodes.SessionFailed, "Secure frame rejected."), cancellationToken);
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
                        _log.Error(nameof(ConnectorSession), "Input forwarding failed: " + exception.Message, exception);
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
            if (messageType != "login" || _rdp is not null)
            {
                await SendStatusEncryptedAsync(ConnectorStatusMessage.Error(ConnectorErrorCodes.SessionFailed, "Unsupported control message."), cancellationToken);
                return;
            }

            var login = _secure!.DeserializeControl<ConnectorLoginRequest>(plaintext);
            await StartRdpSessionAsync(login, cancellationToken);
        }
        catch (JsonException)
        {
            await SendStatusEncryptedAsync(ConnectorStatusMessage.Error(ConnectorErrorCodes.SessionFailed, "Invalid control payload."), cancellationToken);
        }
    }

    private async Task StartRdpSessionAsync(ConnectorLoginRequest login, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(login.Username) || string.IsNullOrEmpty(login.Password))
        {
            await SendStatusEncryptedAsync(ConnectorStatusMessage.Error(ConnectorErrorCodes.InvalidCredentials, "Username and password are required."), cancellationToken);
            return;
        }

        await SendStatusEncryptedAsync(ConnectorStatusMessage.Starting(), cancellationToken);
        try
        {
            var request = new RdpBridgeOpenRequest(
                login.Username.Trim(),
                login.Password,
                login.Width > 0 ? login.Width : 1280,
                login.Height > 0 ? login.Height : 720,
                _rdpPort);
            _rdp = await _bridge.OpenAsync(request, cancellationToken);
            _rdp.VideoFrame += OnVideoFrame;
            await SendStatusEncryptedAsync(ConnectorStatusMessage.Ready(_rdp.Width, _rdp.Height), cancellationToken);
        }
        catch (RdpBridgeException exception)
        {
            _log.Error(nameof(ConnectorSession), "RDP bridge failed: " + exception.Message, exception);
            await SendStatusEncryptedAsync(ConnectorStatusMessage.Error(exception.Code, exception.Message), cancellationToken);
        }
        catch (Exception exception)
        {
            _log.Error(nameof(ConnectorSession), "Unexpected RDP bridge failure: " + exception.Message, exception);
            await SendStatusEncryptedAsync(ConnectorStatusMessage.Error(ConnectorErrorCodes.SessionFailed, "Could not open the RDP session."), cancellationToken);
        }
    }

    private void OnVideoFrame(byte[] frame)
    {
        if (_secure is null || _disposed) return;
        try
        {
            var encrypted = _secure.Encrypt(SecureFrameType.Video, frame);
            _ = _sendAgentFrame(AgentFrameCodec.Wrap(_handle, AgentFrameCodec.KindBinary, encrypted));
        }
        catch (ObjectDisposedException)
        {
        }
        catch (Exception exception)
        {
            _log.Error(nameof(ConnectorSession), "Video forwarding failed: " + exception.Message, exception);
        }
    }

    private Task SendTextJsonAsync<T>(T message, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(message, JsonOptions);
        return _sendAgentFrame(AgentFrameCodec.Wrap(_handle, AgentFrameCodec.KindText, json));
    }

    private async Task SendStatusEncryptedAsync(ConnectorStatusMessage status, CancellationToken cancellationToken)
    {
        if (_secure is null) return;
        var frame = _secure.EncryptJson(SecureFrameType.Control, status);
        await _sendAgentFrame(AgentFrameCodec.Wrap(_handle, AgentFrameCodec.KindBinary, frame));
    }

    public async Task CloseAsync(bool keepWindowsSession)
    {
        if (_disposed) return;
        if (_rdp is not null)
        {
            _rdp.VideoFrame -= OnVideoFrame;
            try
            {
                await _rdp.DisconnectAsync();
            }
            catch (Exception exception)
            {
                _log.Error(nameof(ConnectorSession), "Session disconnect failed: " + exception.Message, exception);
            }
        }
        await DisposeAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        _cts.Cancel();
        if (_rdp is not null)
        {
            try
            {
                await _rdp.DisposeAsync();
            }
            catch
            {
            }
        }
        _secure?.Dispose();
        _cts.Dispose();
    }
}

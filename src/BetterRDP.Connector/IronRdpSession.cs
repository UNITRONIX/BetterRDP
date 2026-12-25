using System.Net.Security;
using System.Threading.Channels;
using BetterRDP.Core.Connector;
using BetterRDP.Core.Models;
using BetterRDP.Core.Services;
using Devolutions.IronRdp;

namespace BetterRDP.Connector;

/// <summary>
/// Owns one IronRDP connection: every Framed/ActiveStage/DecodedImage call,
/// response write and input operation runs on the single actor loop.
/// </summary>
public sealed class IronRdpSession : IRdpBridgeSession
{
    private static readonly TimeSpan InputPollInterval = TimeSpan.FromMilliseconds(4);

    private readonly Framed<SslStream> _framed;
    private readonly ActiveStage _stage;
    private readonly DecodedImage _image;
    private readonly H264Encoder _encoder;
    private readonly H264Packetizer _packetizer = new();
    private readonly RdpInputMapper _inputMapper = new();
    private readonly InputDatabase _inputDatabase = InputDatabase.New();
    private readonly string _clientName;
    private readonly ConnectorAccount _account;
    private readonly ISessionMonitor _sessions;
    private readonly IReadOnlySet<int> _existingSessions;
    private readonly IAppLog _log;
    private readonly int _width;
    private readonly int _height;
    private readonly Channel<byte[]> _input = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(1024)
    {
        SingleReader = true,
        SingleWriter = false,
        FullMode = BoundedChannelFullMode.DropOldest
    });
    private readonly CancellationTokenSource _loopCts = new();
    private readonly TaskCompletionSource _completed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private byte[] _rgba;
    private byte[] _nv12;
    private Task? _loopTask;
    private Task? _wtsTask;
    private int _windowsSessionId;
    private volatile bool _closing;
    private volatile bool _terminated;
    private int _started;
    private int _disconnectCalled;
    private int _closedRaised;
    private bool _disposed;

    public int Width => _width;
    public int Height => _height;

    public event Action<byte[]>? VideoFrame;
    public event Action<string>? Closed;

    public IronRdpSession(
        Framed<SslStream> framed,
        ConnectionResult result,
        ActiveStage stage,
        DecodedImage image,
        H264Encoder encoder,
        string clientName,
        ConnectorAccount account,
        ISessionMonitor sessions,
        IReadOnlySet<int> existingSessions,
        IAppLog log)
    {
        _framed = framed;
        _stage = stage;
        _image = image;
        _encoder = encoder;
        _clientName = clientName;
        _account = account;
        _sessions = sessions;
        _existingSessions = existingSessions;
        _log = log;
        _width = image.Width;
        _height = image.Height;
        _rgba = new byte[(int)image.DataSize];
        _nv12 = new byte[Nv12Converter.RequiredLength(_width, _height)];
        _packetizer.ObserveSequenceHeader(encoder.SequenceHeader);
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Interlocked.Exchange(ref _started, 1) != 0)
            return Task.CompletedTask;
        _loopTask = Task.Run(RunAsync);
        _wtsTask = Task.Run(() => ResolveWindowsSessionLoopAsync(_loopCts.Token));
        return Task.CompletedTask;
    }

    public Task SendInputAsync(byte[] inputJson, CancellationToken cancellationToken)
    {
        if (inputJson.Length == 0 || _closing || _terminated) return Task.CompletedTask;
        _input.Writer.TryWrite(inputJson);
        return Task.CompletedTask;
    }

    public async Task DisconnectAsync()
    {
        if (Interlocked.Exchange(ref _disconnectCalled, 1) == 0)
        {
            _closing = true;
            _input.Writer.TryComplete();
            if (Volatile.Read(ref _started) != 0)
            {
                _loopCts.Cancel();
            }
            else
            {
                await DisposeUnstartedAsync();
                _completed.TrySetResult();
                return;
            }
        }

        try
        {
            await _completed.Task.WaitAsync(TimeSpan.FromSeconds(15));
        }
        catch (TimeoutException)
        {
            _log.Error(nameof(IronRdpSession), "Timed out waiting for the RDP session actor to stop.");
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        await DisconnectAsync();
    }

    private async Task RunAsync()
    {
        Exception? error = null;
        Task<(Devolutions.IronRdp.Action Action, byte[] Payload)>? readTask = null;
        try
        {
            readTask = _framed.ReadPdu(_loopCts.Token);
            while (!_loopCts.IsCancellationRequested)
            {
                await DrainInputsAsync();

                if (readTask.IsCompleted)
                {
                    var pdu = await readTask;
                    if (_terminated) break;
                    var keepGoing = await ProcessPduAsync(pdu.Action, pdu.Payload);
                    if (!keepGoing) break;
                    readTask = _framed.ReadPdu(_loopCts.Token);
                    continue;
                }

                await Task.Delay(InputPollInterval, _loopCts.Token);
            }
        }
        catch (OperationCanceledException) when (_loopCts.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            error = exception;
        }
        finally
        {
            _loopCts.Cancel();
            if (readTask is not null)
            {
                try { await readTask; } catch { }
            }
            await CleanupAsync(error);
        }
    }

    private async Task<bool> ProcessPduAsync(Devolutions.IronRdp.Action action, byte[] payload)
    {
        var outputs = _stage.Process(_image, action, payload);
        return await HandleOutputsAsync(outputs);
    }

    private async Task DrainInputsAsync()
    {
        while (_input.Reader.TryRead(out var payload))
        {
            if (_closing || _terminated) return;
            foreach (var inputEvent in _inputMapper.Parse(payload, _width, _height))
            {
                await ApplyInputAsync(inputEvent);
                if (_loopCts.IsCancellationRequested || _terminated) return;
            }
        }
    }

    private async Task ApplyInputAsync(RdpInputEvent inputEvent)
    {
        Devolutions.IronRdp.Operation operation = inputEvent.Kind switch
        {
            RdpInputKind.MouseMove => MousePosition.New(inputEvent.X, inputEvent.Y).AsMoveOperation(),
            RdpInputKind.MouseButtonDown => MouseButton.New((MouseButtonType)inputEvent.Button).AsOperationMouseButtonPressed(),
            RdpInputKind.MouseButtonUp => MouseButton.New((MouseButtonType)inputEvent.Button).AsOperationMouseButtonReleased(),
            RdpInputKind.MouseWheel => WheelRotations.New(!inputEvent.Horizontal, inputEvent.Rotation).AsOperation(),
            RdpInputKind.KeyDown => Scancode.FromU8(inputEvent.Extended, inputEvent.Scancode).AsOperationKeyPressed(),
            RdpInputKind.KeyUp => Scancode.FromU8(inputEvent.Extended, inputEvent.Scancode).AsOperationKeyReleased(),
            _ => null!
        };
        if (operation is null) return;

        var iterator = _inputDatabase.Apply(operation);
        var outputs = _stage.ProcessFastpathInput(_image, iterator);
        await HandleOutputsAsync(outputs);
    }

    private async Task<bool> HandleOutputsAsync(ActiveStageOutputIterator outputs)
    {
        var graphicsUpdated = false;
        var terminate = false;
        try
        {
            while (!outputs.IsEmpty())
            {
                using var output = outputs.Next()!;
                switch (output.EnumType)
                {
                    case ActiveStageOutputType.GraphicsUpdate:
                        graphicsUpdated = true;
                        break;
                    case ActiveStageOutputType.ResponseFrame:
                        await WriteResponseFrameAsync(output.ResponseFrame);
                        break;
                    case ActiveStageOutputType.Terminate:
                        _terminated = true;
                        terminate = true;
                        _log.Info(nameof(IronRdpSession), "RDP server terminated the session: " + output.Terminate);
                        break;
                    case ActiveStageOutputType.LogonErrors:
                        _log.Info(nameof(IronRdpSession), "RDP logon error reported by the server.");
                        break;
                    case ActiveStageOutputType.SessionId:
                        _log.Info(nameof(IronRdpSession), "RDP session id: " + output.SessionId);
                        break;
                }
            }
        }
        finally
        {
            outputs.Dispose();
        }

        if (graphicsUpdated && !terminate)
            await EncodeFrameAsync();
        return !terminate;
    }

    private async Task WriteResponseFrameAsync(VecU8? frame)
    {
        if (frame is null) return;
        using (frame)
        {
            var size = (int)frame.Size;
            if (size <= 0) return;
            var bytes = new byte[size];
            frame.Fill(bytes);
            await _framed.Write(bytes);
        }
    }

    private Task EncodeFrameAsync()
    {
        var dataSize = (int)_image.DataSize;
        if (_rgba.Length != dataSize) _rgba = new byte[dataSize];
        _image.FillData(_rgba);
        Nv12Converter.ConvertRgbaToNv12(_rgba, _width, _height, _nv12);
        var samples = _encoder.Encode(_nv12);
        if (_encoder.SequenceHeader is { Length: > 0 } sequenceHeader)
            _packetizer.ObserveSequenceHeader(sequenceHeader);
        foreach (var sample in samples)
        {
            var packet = _packetizer.BuildPacket(sample, _width, _height);
            VideoFrame?.Invoke(packet);
        }
        return Task.CompletedTask;
    }

    private async Task ReleaseInputsAsync()
    {
        try
        {
            foreach (var inputEvent in _inputMapper.ReleaseAll())
            {
                var operation = inputEvent.Kind switch
                {
                    RdpInputKind.MouseButtonUp => MouseButton.New((MouseButtonType)inputEvent.Button).AsOperationMouseButtonReleased(),
                    RdpInputKind.KeyUp => Scancode.FromU8(inputEvent.Extended, inputEvent.Scancode).AsOperationKeyReleased(),
                    _ => null!
                };
                if (operation is null) continue;
                var iterator = _inputDatabase.Apply(operation);
                var outputs = _stage.ProcessFastpathInput(_image, iterator);
                try
                {
                    while (!outputs.IsEmpty())
                    {
                        using var output = outputs.Next()!;
                        if (output.EnumType == ActiveStageOutputType.ResponseFrame)
                            await WriteResponseFrameAsync(output.ResponseFrame);
                    }
                }
                finally
                {
                    outputs.Dispose();
                }
            }
        }
        catch (Exception exception)
        {
            _log.Error(nameof(IronRdpSession), "Releasing held input failed: " + exception.GetType().Name);
        }
    }

    private async Task GracefulShutdownAsync()
    {
        try
        {
            var outputs = _stage.GracefulShutdown();
            var firstResponse = true;
            try
            {
                while (!outputs.IsEmpty())
                {
                    using var output = outputs.Next()!;
                    if (output.EnumType == ActiveStageOutputType.ResponseFrame)
                    {
                        if (firstResponse) firstResponse = false;
                        await WriteResponseFrameAsync(output.ResponseFrame);
                    }
                }
            }
            finally
            {
                outputs.Dispose();
            }
            _log.Info(nameof(IronRdpSession), "RDP graceful shutdown sent.");
        }
        catch (Exception exception)
        {
            _log.Error(nameof(IronRdpSession), "RDP graceful shutdown failed: " + exception.GetType().Name);
        }
    }

    private async Task CleanupAsync(Exception? error)
    {
        await ReleaseInputsAsync();
        if (!_terminated)
            await GracefulShutdownAsync();

        await CancelWtsResolverAsync();
        try
        {
            var sessionId = Volatile.Read(ref _windowsSessionId);
            if (sessionId == 0)
                sessionId = await MatchWindowsSessionAsync(CancellationToken.None) ?? 0;
            if (sessionId > 0)
            {
                await _sessions.DisconnectAsync(sessionId, CancellationToken.None)
                    .WaitAsync(TimeSpan.FromSeconds(5));
                _log.Info(nameof(IronRdpSession), $"Disconnected Windows session {sessionId}; reconnect is possible within the cleanup grace period, after which the session is logged off.");
            }
        }
        catch (Exception exception)
        {
            _log.Error(nameof(IronRdpSession), "WTS disconnect failed: " + exception.Message);
        }

        DisposeResources();
        _completed.TrySetResult();

        if (!_closing && Interlocked.Exchange(ref _closedRaised, 1) == 0)
        {
            var code = error is not null
                ? RdpErrorMapper.MapException(error, connecting: false)
                : ConnectorErrorCodes.SessionFailed;
            try { Closed?.Invoke(code); } catch { }
        }
    }

    private async Task DisposeUnstartedAsync()
    {
        await CancelWtsResolverAsync();
        DisposeResources();
    }

    private async Task CancelWtsResolverAsync()
    {
        _loopCts.Cancel();
        if (_wtsTask is not null)
        {
            try { await _wtsTask.WaitAsync(TimeSpan.FromSeconds(2)); } catch { }
        }
    }

    private void DisposeResources()
    {
        try { _encoder.Dispose(); } catch { }
        try { _image.Dispose(); } catch { }
        try { _stage.Dispose(); } catch { }
        try
        {
            var (stream, _) = _framed.GetInner();
            stream?.Dispose();
        }
        catch
        {
        }
    }

    private async Task ResolveWindowsSessionLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var sessionId = await MatchWindowsSessionAsync(cancellationToken);
                if (sessionId is > 0)
                {
                    Volatile.Write(ref _windowsSessionId, sessionId.Value);
                    _log.Info(nameof(IronRdpSession), $"Matched RDP session to Windows session {sessionId.Value} ({_clientName}).");
                    return;
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception exception)
            {
                _log.Error(nameof(IronRdpSession), "WTS session matching failed: " + exception.Message);
            }

            try
            {
                await Task.Delay(200, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task<int?> MatchWindowsSessionAsync(CancellationToken cancellationToken)
    {
        var sessions = await _sessions.GetSessionsAsync(cancellationToken);
        HostSession? fallback = null;
        foreach (var session in sessions)
        {
            if (string.IsNullOrWhiteSpace(session.ClientName) ||
                !string.Equals(session.ClientName, _clientName, StringComparison.OrdinalIgnoreCase))
                continue;

            if (string.IsNullOrWhiteSpace(session.UserName) ||
                !string.Equals(session.UserName, _account.DisplayUser, StringComparison.OrdinalIgnoreCase))
                continue;

            if (!_existingSessions.Contains(session.SessionId))
                return session.SessionId;
            fallback ??= session;
        }
        return fallback?.SessionId;
    }
}

using System.Net.Security;
using BetterRDP.Core.Connector;
using BetterRDP.Core.Models;
using BetterRDP.Core.Services;
using BetterRDP.WindowsHost.Rdp;
using Devolutions.IronRdp;

namespace BetterRDP.Connector;

public sealed class IronRdpBridge : IRdpBridge
{
    private const int MinWidth = 640;
    private const int MaxWidth = 3840;
    private const int MinHeight = 480;
    private const int MaxHeight = 2160;
    private static readonly TimeSpan EngineCacheDuration = TimeSpan.FromSeconds(2);

    private readonly ISessionHostEngine _engine;
    private readonly ISessionMonitor _sessions;
    private readonly IAppLog _log;
    private readonly ConnectorLoginThrottle _throttle;
    private readonly object _engineCacheSync = new();
    private EngineStatus? _engineCache;
    private DateTime _engineCacheAt;

    public IronRdpBridge(
        ISessionHostEngine engine,
        ISessionMonitor sessions,
        IAppLog log,
        ConnectorLoginThrottle throttle)
    {
        _engine = engine;
        _sessions = sessions;
        _log = log;
        _throttle = throttle;
    }

    public async Task<IRdpBridgeSession> OpenAsync(RdpBridgeOpenRequest request, CancellationToken cancellationToken)
    {
        var account = ConnectorAccount.Parse(request.Username);
        if (account.UserName.Length == 0 || string.IsNullOrEmpty(request.Password))
            throw new RdpBridgeException(ConnectorErrorCodes.InvalidCredentials,
                ConnectorErrorCodes.GenericMessage(ConnectorErrorCodes.InvalidCredentials));

        if (!ConnectorAccessPolicy.IsAllowed(account, request.AllowedAccounts))
            throw new RdpBridgeException(ConnectorErrorCodes.AccountUnavailable,
                ConnectorErrorCodes.GenericMessage(ConnectorErrorCodes.AccountUnavailable));

        if (_throttle.IsBlocked(account.ThrottleKey, out _))
            throw new RdpBridgeException(ConnectorErrorCodes.RateLimited,
                ConnectorErrorCodes.GenericMessage(ConnectorErrorCodes.RateLimited));

        var width = NormalizeDimension(request.Width, MinWidth, MaxWidth, 1280);
        var height = NormalizeDimension(request.Height, MinHeight, MaxHeight, 720);
        var port = await PreflightAsync(request.RdpPort, cancellationToken).ConfigureAwait(false);

        var existingSessions = await SnapshotWindowsSessionsAsync(cancellationToken).ConfigureAwait(false);
        var clientName = SessionClientName.Create(request.DeviceId);

        var builder = TryCreateBuilder();
        builder.WithUsernameAndPassword(account.UserName, request.Password);
        if (account.Domain.Length > 0) builder.Domain = account.Domain;
        builder.SetDesktopSize((ushort)height, (ushort)width);
        builder.ClientName = clientName;
        builder.ClientDir = @"C:\";
        builder.EnableCredssp = true;
        builder.EnableTls = true;
        builder.PerformanceFlags = PerformanceFlags.NewDefault();
        var config = builder.Build();

        ConnectionResult result;
        Framed<SslStream> framed;
        using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        connectCts.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            (result, framed) = await Connection.Connect(config, "127.0.0.1", null, port, connectCts.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw Fail(account, ConnectorErrorCodes.RdpUnavailable, new TimeoutException("RDP connection timed out."));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            var code = RdpErrorMapper.MapException(exception, connecting: true);
            throw Fail(account, code, exception);
        }

        _throttle.RecordSuccess(account.ThrottleKey);

        ActiveStage? stage = null;
        DecodedImage? image = null;
        H264Encoder? encoder = null;
        try
        {
            var desktopWidth = (int)result.DesktopSize.Width;
            var desktopHeight = (int)result.DesktopSize.Height;
            if (desktopWidth <= 0 || desktopHeight <= 0 || (desktopWidth & 1) != 0 || (desktopHeight & 1) != 0)
                throw new InvalidOperationException("RDP server returned an unsupported desktop size.");
            encoder = H264Encoder.Create(desktopWidth, desktopHeight);
            stage = ActiveStage.New(result);
            // ActiveStage.New consumes ConnectionResult; reuse the captured size.
            image = DecodedImage.New(PixelFormat.RgbA32, (ushort)desktopWidth, (ushort)desktopHeight);
            _log.Info(nameof(IronRdpBridge), $"RDP session opened ({desktopWidth}x{desktopHeight}, hardware encoder={encoder.IsHardware}).");
            return new IronRdpSession(
                framed,
                result,
                stage,
                image,
                encoder,
                clientName,
                account,
                _sessions,
                existingSessions,
                _log);
        }
        catch (Exception exception)
        {
            try { encoder?.Dispose(); } catch { }
            try { image?.Dispose(); } catch { }
            try { stage?.Dispose(); } catch { }
            try
            {
                var (stream, _) = framed.GetInner();
                stream?.Dispose();
            }
            catch
            {
            }
            _log.Error(nameof(IronRdpBridge), $"RDP session initialization failed: {Describe(exception)}", exception);
            throw new RdpBridgeException(ConnectorErrorCodes.SessionFailed,
                $"{ConnectorErrorCodes.GenericMessage(ConnectorErrorCodes.SessionFailed)} ({Describe(exception)})");
        }
    }

    private RdpBridgeException Fail(ConnectorAccount account, string code, Exception exception)
    {
        if (code is ConnectorErrorCodes.InvalidCredentials or ConnectorErrorCodes.AccountUnavailable)
            _throttle.RecordFailure(account.ThrottleKey);
        _log.Error(nameof(IronRdpBridge), $"RDP connection failed ({code}): {Describe(exception)}", exception);
        return new RdpBridgeException(code,
            $"{ConnectorErrorCodes.GenericMessage(code)} ({Describe(exception)})");
    }

    private static string Describe(Exception exception)
    {
        var message = (exception.Message ?? string.Empty).ReplaceLineEndings(" ").Trim();
        if (message.Length > 240)
            message = message[..240] + "…";
        return message.Length == 0
            ? exception.GetType().Name
            : $"{exception.GetType().Name}: {message}";
    }

    private async Task<int> PreflightAsync(int requestedPort, CancellationToken cancellationToken)
    {
        var engine = await GetEngineStatusCachedAsync(cancellationToken).ConfigureAwait(false);
        if (engine.Capability != EngineCapability.Ready)
            throw new RdpBridgeException(ConnectorErrorCodes.EngineNotReady,
                ConnectorErrorCodes.GenericMessage(ConnectorErrorCodes.EngineNotReady));

        if (!WindowsRdpStatus.IsRemoteDesktopEnabled() || !WindowsRdpStatus.IsNlaRequired())
            throw new RdpBridgeException(ConnectorErrorCodes.RdpUnavailable,
                ConnectorErrorCodes.GenericMessage(ConnectorErrorCodes.RdpUnavailable));

        if (!WindowsRdpStatus.TryReadListenerPort(out var registryPort) ||
            requestedPort <= 0 ||
            requestedPort != registryPort ||
            !WindowsRdpStatus.ProbeLoopback(registryPort))
        {
            throw new RdpBridgeException(ConnectorErrorCodes.RdpUnavailable,
                ConnectorErrorCodes.GenericMessage(ConnectorErrorCodes.RdpUnavailable));
        }

        return registryPort;
    }

    private async Task<EngineStatus> GetEngineStatusCachedAsync(CancellationToken cancellationToken)
    {
        lock (_engineCacheSync)
        {
            if (_engineCache is not null && DateTime.UtcNow - _engineCacheAt < EngineCacheDuration)
                return _engineCache;
        }

        var status = await _engine.GetStatusAsync(cancellationToken).ConfigureAwait(false);
        lock (_engineCacheSync)
        {
            _engineCache = status;
            _engineCacheAt = DateTime.UtcNow;
        }
        return status;
    }

    private async Task<IReadOnlySet<int>> SnapshotWindowsSessionsAsync(CancellationToken cancellationToken)
    {
        try
        {
            var sessions = await _sessions.GetSessionsAsync(cancellationToken).ConfigureAwait(false);
            return sessions.Select(session => session.SessionId).ToHashSet();
        }
        catch (Exception exception)
        {
            _log.Error(nameof(IronRdpBridge), "WTS snapshot failed: " + exception.Message);
            return new HashSet<int>();
        }
    }

    private static ConfigBuilder TryCreateBuilder()
    {
        try
        {
            return ConfigBuilder.New();
        }
        catch (Exception exception) when (exception is DllNotFoundException or BadImageFormatException or TypeInitializationException)
        {
            throw new RdpBridgeException(ConnectorErrorCodes.RdpUnavailable,
                ConnectorErrorCodes.GenericMessage(ConnectorErrorCodes.RdpUnavailable), exception);
        }
    }

    internal static int NormalizeDimension(int value, int min, int max, int fallback)
    {
        if (value <= 0) value = fallback;
        value = Math.Clamp(value, min, max);
        if ((value & 1) != 0)
            value = value < max ? value + 1 : value - 1;
        return value;
    }
}

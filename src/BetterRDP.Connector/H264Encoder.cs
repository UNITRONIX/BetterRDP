using System.Runtime.InteropServices;
using SharpGen.Runtime;
using Vortice.MediaFoundation;

namespace BetterRDP.Connector;

/// <summary>
/// Media Foundation H.264 encoder with a low-latency hardware path (async MFT
/// events) and a software fallback. Each session owns its own MFT instance.
/// </summary>
public sealed class H264Encoder : IDisposable
{
    private const int DefaultFps = 30;
    private const int OutputStreamProvidesSamples = 0x100;
    private const int MfTransformNeedMoreInput = unchecked((int)0xC00D6D72);
    private const int MfTransformStreamChange = unchecked((int)0xC00D6D61);
    private const int MfNoEventsAvailable = unchecked((int)0xC00D3E80);
    private static readonly TimeSpan DefaultEncodeTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan DefaultHardwareProbeTimeout = TimeSpan.FromMilliseconds(1500);
    private static readonly object MediaSync = new();
    private static bool _mediaStarted;

    private readonly IMFTransform _transform;
    private readonly IMFMediaEventGenerator? _events;
    private readonly bool _async;
    private readonly long _frameDuration;
    private readonly TimeSpan _encodeTimeout;
    private bool _mftProvidesSamples;
    private int _outputCapacity;
    private long _frameIndex;
    private bool _needInput;
    private bool _started;
    private bool _disposed;
    private byte[]? _sequenceHeader;

    public int Width { get; }
    public int Height { get; }
    public bool IsHardware { get; }
    public byte[]? SequenceHeader => _sequenceHeader;

    private H264Encoder(
        IMFTransform transform,
        IMFMediaEventGenerator? events,
        bool async,
        bool hardware,
        int width,
        int height,
        int fps,
        TimeSpan encodeTimeout)
    {
        _transform = transform;
        _events = events;
        _async = async;
        IsHardware = hardware;
        Width = width;
        Height = height;
        _frameDuration = 10_000_000L / Math.Max(1, fps);
        _encodeTimeout = encodeTimeout;
        ReadOutputInfo();
        ObserveSequenceHeader();
    }

    public static H264Encoder Create(
        int width,
        int height,
        int fps = DefaultFps,
        bool allowHardware = true,
        TimeSpan? hardwareTimeout = null)
    {
        EnsureMediaFoundation();
        if ((width & 1) != 0 || (height & 1) != 0 || width <= 0 || height <= 0)
            throw new ArgumentException("H.264 dimensions must be positive and even.");

        if (allowHardware)
        {
            var probeTimeout = hardwareTimeout ?? DefaultHardwareProbeTimeout;
            var hardware = TryCreateHardware(width, height, fps, probeTimeout);
            if (hardware is not null) return hardware;
        }

        return CreateSoftware(width, height, fps);
    }

    public byte[]? ProbeSynthetic(TimeSpan? timeout = null)
    {
        var frame = new byte[Width * Height * 3 / 2];
        Array.Fill(frame, (byte)128);
        var outputs = EncodeInternal(frame, timeout ?? DefaultHardwareProbeTimeout);
        return outputs.Count > 0 ? outputs[0] : null;
    }

    public IReadOnlyList<byte[]> Encode(byte[] nv12)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (nv12.Length < Width * Height * 3 / 2)
            throw new ArgumentException("NV12 frame is smaller than the configured size.", nameof(nv12));
        return EncodeInternal(nv12, _encodeTimeout);
    }

    private static H264Encoder? TryCreateHardware(int width, int height, int fps, TimeSpan probeTimeout)
    {
        var inputInfo = new RegisterTypeInfo
        {
            GuidMajorType = MediaTypeGuids.Video,
            GuidSubtype = VideoFormatGuids.NV12
        };
        var outputInfo = new RegisterTypeInfo
        {
            GuidMajorType = MediaTypeGuids.Video,
            GuidSubtype = VideoFormatGuids.H264
        };

        using var activates = MediaFactory.MFTEnumEx(
            TransformCategoryGuids.VideoEncoder,
            (uint)(EnumFlag.EnumFlagHardware | EnumFlag.EnumFlagSortandfilter),
            inputInfo,
            outputInfo);

        foreach (var activate in activates)
        {
            H264Encoder? probe = null;
            try
            {
                probe = TryActivate(activate, width, height, fps, hardware: true, probeTimeout);
                if (probe is null) continue;
                probe.EnsureStarted();
                if (probe.ProbeSynthetic(probeTimeout) is null)
                    continue;

                probe.Dispose();
                probe = null;
                var instance = TryActivate(activate, width, height, fps, hardware: true, probeTimeout);
                if (instance is not null)
                {
                    instance.EnsureStarted();
                    return instance;
                }
            }
            catch
            {
                probe?.Dispose();
            }
            finally
            {
                probe?.Dispose();
            }
        }

        return null;
    }

    private static H264Encoder CreateSoftware(int width, int height, int fps)
    {
        var inputInfo = new RegisterTypeInfo
        {
            GuidMajorType = MediaTypeGuids.Video,
            GuidSubtype = VideoFormatGuids.NV12
        };
        var outputInfo = new RegisterTypeInfo
        {
            GuidMajorType = MediaTypeGuids.Video,
            GuidSubtype = VideoFormatGuids.H264
        };

        using var activates = MediaFactory.MFTEnumEx(
            TransformCategoryGuids.VideoEncoder,
            (uint)(EnumFlag.EnumFlagSortandfilter | EnumFlag.EnumFlagSyncmft),
            inputInfo,
            outputInfo);

        foreach (var activate in activates)
        {
            var instance = TryActivate(activate, width, height, fps, hardware: false, DefaultEncodeTimeout);
            if (instance is null) continue;
            instance.EnsureStarted();
            return instance;
        }

        throw new InvalidOperationException("No usable H.264 encoder MFT is available.");
    }

    private static H264Encoder? TryActivate(
        IMFActivate activate,
        int width,
        int height,
        int fps,
        bool hardware,
        TimeSpan encodeTimeout)
    {
        IMFTransform? transform = null;
        IMFMediaEventGenerator? events = null;
        try
        {
            transform = activate.ActivateObject<IMFTransform>();
            var async = IsAsyncTransform(transform);
            if (!hardware && async)
            {
                transform.Dispose();
                return null;
            }

            Configure(transform, width, height, fps);
            if (async)
                events = transform.QueryInterface<IMFMediaEventGenerator>();
            return new H264Encoder(transform, events, async, hardware, width, height, fps, encodeTimeout);
        }
        catch
        {
            events?.Dispose();
            transform?.Dispose();
            return null;
        }
    }

    private static bool IsAsyncTransform(IMFTransform transform)
    {
        try
        {
            return transform.Attributes.GetUInt32(TransformAttributeKeys.TransformAsync) != 0;
        }
        catch
        {
            return false;
        }
    }

    private static void Configure(IMFTransform transform, int width, int height, int fps)
    {
        try
        {
            transform.Attributes.Set(TransformAttributeKeys.TransformAsyncUnlock, 1u);
        }
        catch
        {
            // Synchronous MFTs do not expose the unlock attribute.
        }

        try
        {
            transform.Attributes.Set(SinkWriterAttributeKeys.LowLatency, true);
        }
        catch
        {
            // Low-latency hint is optional on some vendors.
        }

        using var output = MediaFactory.MFCreateMediaType();
        output.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
        output.Set(MediaTypeAttributeKeys.Subtype, VideoFormatGuids.H264);
        output.Set(MediaTypeAttributeKeys.FrameSize, ((ulong)(uint)width << 32) | (uint)height);
        output.Set(MediaTypeAttributeKeys.FrameRate, ((ulong)(uint)fps << 32) | 1);
        output.Set(MediaTypeAttributeKeys.InterlaceMode, (uint)VideoInterlaceMode.Progressive);
        output.Set(MediaTypeAttributeKeys.AvgBitrate, BitrateFor(width, height));
        output.Set(MediaTypeAttributeKeys.Mpeg2Profile, 77u);
        output.Set(MediaTypeAttributeKeys.MaxKeyframeSpacing, (uint)(fps * 2));
        transform.SetOutputType(0, output, 0);

        using var input = MediaFactory.MFCreateMediaType();
        input.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
        input.Set(MediaTypeAttributeKeys.Subtype, VideoFormatGuids.NV12);
        input.Set(MediaTypeAttributeKeys.FrameSize, ((ulong)(uint)width << 32) | (uint)height);
        input.Set(MediaTypeAttributeKeys.FrameRate, ((ulong)(uint)fps << 32) | 1);
        input.Set(MediaTypeAttributeKeys.InterlaceMode, (uint)VideoInterlaceMode.Progressive);
        transform.SetInputType(0, input, 0);
    }

    private static uint BitrateFor(int width, int height)
    {
        var bits = (long)width * height * 3;
        return (uint)Math.Clamp(bits, 1_500_000, 8_000_000);
    }

    private void EnsureStarted()
    {
        if (_started) return;
        if (_async)
        {
            try { _transform.ProcessMessage(TMessageType.MessageCommandFlush, UIntPtr.Zero); } catch { }
        }
        _transform.ProcessMessage(TMessageType.MessageNotifyBeginStreaming, UIntPtr.Zero);
        _transform.ProcessMessage(TMessageType.MessageNotifyStartOfStream, UIntPtr.Zero);
        _started = true;
        _needInput = !_async;
    }

    private IReadOnlyList<byte[]> EncodeInternal(byte[] nv12, TimeSpan timeout)
    {
        if (!_started) EnsureStarted();

        using var sample = MediaFactory.MFCreateSample();
        sample.SampleTime = _frameIndex * _frameDuration;
        sample.SampleDuration = _frameDuration;
        using var buffer = MediaFactory.MFCreateMemoryBuffer(nv12.Length);
        buffer.Lock(out var pointer, out _, out _);
        try
        {
            Marshal.Copy(nv12, 0, pointer, nv12.Length);
        }
        finally
        {
            buffer.Unlock();
        }
        buffer.CurrentLength = nv12.Length;
        sample.AddBuffer(buffer);
        _frameIndex++;

        if (!_async)
        {
            _transform.ProcessInput(0, sample, 0);
            return ProcessAvailableOutputs();
        }

        var deadline = DateTime.UtcNow + timeout;
        if (!_needInput)
        {
            WaitForNeedInput(deadline);
        }

        try
        {
            _transform.ProcessInput(0, sample, 0);
        }
        catch (SharpGenException exception) when (exception.ResultCode.Code == unchecked((int)0xC00D36B5))
        {
            // MF_E_NOTACCEPTING: an older MFT did not signal input readiness.
            WaitForNeedInput(deadline);
            _transform.ProcessInput(0, sample, 0);
        }
        _needInput = false;

        var outputs = new List<byte[]>();
        while (DateTime.UtcNow < deadline)
        {
            var ev = TryGetEvent();
            if (ev is null)
            {
                if (outputs.Count > 0) break;
                Thread.Sleep(1);
                continue;
            }

            using (ev)
            {
                switch (ev.EventType)
                {
                    case MediaEventTypes.TransformNeedInput:
                        _needInput = true;
                        break;
                    case MediaEventTypes.TransformHaveOutput:
                        outputs.AddRange(ProcessAvailableOutputs());
                        break;
                    case MediaEventTypes.TransformDrainComplete:
                        break;
                }
            }

            if (outputs.Count > 0) break;
        }

        if (outputs.Count == 0)
            throw new TimeoutException("Media Foundation encoder produced no output in time.");
        return outputs;
    }

    private void WaitForNeedInput(DateTime deadline)
    {
        while (!_needInput)
        {
            if (DateTime.UtcNow >= deadline)
                throw new TimeoutException("Media Foundation encoder did not request input in time.");
            var ev = TryGetEvent();
            if (ev is null)
            {
                Thread.Sleep(1);
                continue;
            }
            using (ev)
            {
                switch (ev.EventType)
                {
                    case MediaEventTypes.TransformNeedInput:
                        _needInput = true;
                        break;
                    case MediaEventTypes.TransformHaveOutput:
                        ProcessAvailableOutputs();
                        break;
                }
            }
        }
    }

    private IMFMediaEvent? TryGetEvent()
    {
        if (_events is null) return null;
        try
        {
            return _events.GetEvent(1);
        }
        catch (Exception exception) when (IsNoEvents(exception))
        {
            return null;
        }
    }

    private static bool IsNoEvents(Exception exception)
    {
        if (exception is SharpGenException sharpGen)
            return sharpGen.ResultCode.Code == MfNoEventsAvailable;
        return exception.HResult == MfNoEventsAvailable;
    }

    private List<byte[]> ProcessAvailableOutputs()
    {
        var outputs = new List<byte[]>();
        while (true)
        {
            IMFSample? provided = null;
            IMFMediaBuffer? providedBuffer = null;
            if (!_mftProvidesSamples)
            {
                provided = MediaFactory.MFCreateSample();
                providedBuffer = MediaFactory.MFCreateMemoryBuffer(_outputCapacity);
                provided.AddBuffer(providedBuffer);
            }

            var output = new OutputDataBuffer { StreamID = 0, Sample = provided };
            var status = default(ProcessOutputStatus);
            var result = _transform.ProcessOutput(ProcessOutputFlags.None, 1, ref output, out status);
            if (result.Failure)
            {
                providedBuffer?.Dispose();
                provided?.Dispose();
                if (result.Code == MfTransformNeedMoreInput)
                    break;
                if (result.Code == MfTransformStreamChange)
                {
                    HandleStreamChange();
                    continue;
                }
                throw new InvalidOperationException($"Media Foundation ProcessOutput failed (0x{result.Code:X8}).");
            }

            if (output.Sample is null)
            {
                providedBuffer?.Dispose();
                provided?.Dispose();
                break;
            }

            using (var sample = output.Sample)
            {
                providedBuffer?.Dispose();
                var bytes = ReadSample(sample);
                if (bytes.Length > 0) outputs.Add(bytes);
            }
            // Drain any additional ready outputs until NEED_MORE_INPUT.
        }
        return outputs;
    }

    private void HandleStreamChange()
    {
        using var type = _transform.GetOutputAvailableType(0, 0);
        _transform.SetOutputType(0, type, 0);
        ReadOutputInfo();
        ObserveSequenceHeader();
    }

    private void ReadOutputInfo()
    {
        var info = _transform.GetOutputStreamInfo(0);
        _mftProvidesSamples = (info.Flags & OutputStreamProvidesSamples) != 0;
        _outputCapacity = Math.Max(info.Size, Math.Max(256 * 1024, Width * Height * 2));
    }

    private void ObserveSequenceHeader()
    {
        try
        {
            using var type = _transform.GetOutputCurrentType(0);
            var blob = type.GetBlob(MediaTypeAttributeKeys.MpegSequenceHeader);
            if (blob.Length > 0)
                _sequenceHeader = H264Bitstream.NormalizeToAnnexB(blob);
        }
        catch
        {
            // The first keyframe may be the only place SPS/PPS is exposed.
        }
    }

    private static byte[] ReadSample(IMFSample sample)
    {
        var length = sample.TotalLength;
        if (length <= 0) return Array.Empty<byte>();
        var bytes = new byte[length];
        using var buffer = sample.ConvertToContiguousBuffer();
        buffer.Lock(out var pointer, out _, out _);
        try
        {
            Marshal.Copy(pointer, bytes, 0, bytes.Length);
        }
        finally
        {
            buffer.Unlock();
        }
        return bytes;
    }

    private static void EnsureMediaFoundation()
    {
        if (_mediaStarted) return;
        lock (MediaSync)
        {
            if (_mediaStarted) return;
            MediaFactory.MFStartup(false).CheckError();
            _mediaStarted = true;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            if (_started)
            {
                try { _transform.ProcessMessage(TMessageType.MessageNotifyEndOfStream, UIntPtr.Zero); } catch { }
                try { _transform.ProcessMessage(TMessageType.MessageNotifyEndStreaming, UIntPtr.Zero); } catch { }
                if (_async)
                {
                    try { _transform.ProcessMessage(TMessageType.MessageCommandFlush, UIntPtr.Zero); } catch { }
                }
            }
        }
        catch
        {
        }
        _events?.Dispose();
        _transform.Dispose();
    }
}

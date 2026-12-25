using System.Runtime.InteropServices;
using BetterRDP.Core;
using BetterRDP.Core.Models;
using BetterRDP.Core.Services;
using BetterRDP.Core.Sessions;

namespace BetterRDP.WindowsHost.Wts;

public sealed class WtsSessionMonitor : ISessionMonitor
{
    public Task<IReadOnlyList<HostSession>> GetSessionsAsync(CancellationToken cancellationToken)
        => Task.Run(() => GetSessions(cancellationToken), cancellationToken);

    public Task<TimeSpan?> GetIdleDurationAsync(int sessionId, CancellationToken cancellationToken)
        => Task.Run(() => QueryIdleDuration(sessionId), cancellationToken);

    public Task DisconnectAsync(int sessionId, CancellationToken cancellationToken)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!WtsNative.WTSDisconnectSession(WtsNative.CurrentServer, sessionId, false))
            {
                throw Win32(L.Get("wts.op.disconnect"));
            }
        }, cancellationToken);

    public Task LogoffAsync(int sessionId, CancellationToken cancellationToken)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!WtsNative.WTSLogoffSession(WtsNative.CurrentServer, sessionId, false))
            {
                throw Win32(L.Get("wts.op.logoff"));
            }
        }, cancellationToken);

    public Task SendMessageAsync(int sessionId, string title, string text, CancellationToken cancellationToken)
        => Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(text))
            {
                throw new HostOperationException(L.Get("wts.message.empty"));
            }

            title = string.IsNullOrWhiteSpace(title) ? "BetterRDP" : title.Trim();
            text = text.Trim();
            if (!WtsNative.WTSSendMessage(
                    WtsNative.CurrentServer,
                    sessionId,
                    title,
                    title.Length * 2,
                    text,
                    text.Length * 2,
                    0,
                    0,
                    out _,
                    false))
            {
                throw Win32(L.Get("wts.op.send"));
            }
        }, cancellationToken);

    private static IReadOnlyList<HostSession> GetSessions(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!WtsNative.WTSEnumerateSessions(
                WtsNative.CurrentServer,
                0,
                WtsNative.SessionInfoVersion,
                out var buffer,
                out var count))
        {
            throw Win32(L.Get("wts.op.enumerate"));
        }

        try
        {
            var current = CurrentSessionId();
            var stride = Marshal.SizeOf<WtsNative.SessionInfo>();
            var sessions = new List<HostSession>(count);
            for (var index = 0; index < count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var info = Marshal.PtrToStructure<WtsNative.SessionInfo>(IntPtr.Add(buffer, index * stride));
                var station = Marshal.PtrToStringUni(info.WinStationName);
                var user = QueryString(info.SessionId, WtsNative.InfoClass.UserName);
                var domain = QueryString(info.SessionId, WtsNative.InfoClass.DomainName);
                var client = QueryString(info.SessionId, WtsNative.InfoClass.ClientName);
                var protocol = QueryInt16(info.SessionId, WtsNative.InfoClass.ClientProtocolType);
                var address = QueryAddress(info.SessionId);
                var wtsInfo = QueryWtsInfo(info.SessionId);
                sessions.Add(new HostSession(
                    info.SessionId,
                    user ?? "",
                    string.IsNullOrWhiteSpace(domain) ? null : domain,
                    SessionMapper.MapState(info.State),
                    SessionMapper.MapProtocol(protocol, station),
                    string.IsNullOrWhiteSpace(client) ? null : client,
                    address,
                    station,
                    current.HasValue && current.Value == info.SessionId,
                    ConnectedUtc: FromFileTimeUtc(wtsInfo?.ConnectTime ?? 0),
                    DisconnectedUtc: FromFileTimeUtc(wtsInfo?.DisconnectTime ?? 0)));
            }

            return sessions;
        }
        finally
        {
            WtsNative.WTSFreeMemory(buffer);
        }
    }

    private static int? CurrentSessionId()
    {
        if (!WtsNative.ProcessIdToSessionId(WtsNative.GetCurrentProcessId(), out var sessionId))
        {
            return null;
        }

        return unchecked((int)sessionId);
    }

    private static TimeSpan? QueryIdleDuration(int sessionId)
    {
        if (QueryWtsInfo(sessionId) is not { } info
            || info.LastInputTime <= 0
            || info.CurrentTime <= 0
            || info.CurrentTime < info.LastInputTime)
        {
            return null;
        }

        // WTSINFO times are FILETIME (100-ns ticks since 1601).
        return TimeSpan.FromTicks(info.CurrentTime - info.LastInputTime);
    }

    private static WtsNative.WtsInfo? QueryWtsInfo(int sessionId)
    {
        if (!WtsNative.WTSQuerySessionInformation(
                WtsNative.CurrentServer,
                sessionId,
                WtsNative.InfoClass.SessionInfo,
                out var buffer,
                out var bytes))
        {
            return null;
        }

        if (buffer == IntPtr.Zero || bytes < Marshal.SizeOf<WtsNative.WtsInfo>())
        {
            if (buffer != IntPtr.Zero)
            {
                WtsNative.WTSFreeMemory(buffer);
            }

            return null;
        }

        try
        {
            return Marshal.PtrToStructure<WtsNative.WtsInfo>(buffer);
        }
        finally
        {
            WtsNative.WTSFreeMemory(buffer);
        }
    }

    private static DateTimeOffset? FromFileTimeUtc(long value)
    {
        if (value <= 0)
        {
            return null;
        }

        try
        {
            return new DateTimeOffset(DateTime.FromFileTimeUtc(value));
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static string? QueryString(int sessionId, WtsNative.InfoClass infoClass)
    {
        if (!WtsNative.WTSQuerySessionInformation(WtsNative.CurrentServer, sessionId, infoClass, out var buffer, out _)
            || buffer == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringUni(buffer);
        }
        finally
        {
            WtsNative.WTSFreeMemory(buffer);
        }
    }

    private static int? QueryInt16(int sessionId, WtsNative.InfoClass infoClass)
    {
        if (!WtsNative.WTSQuerySessionInformation(WtsNative.CurrentServer, sessionId, infoClass, out var buffer, out var bytes)
            || buffer == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return bytes >= 2 ? Marshal.ReadInt16(buffer) : null;
        }
        finally
        {
            WtsNative.WTSFreeMemory(buffer);
        }
    }

    private static string? QueryAddress(int sessionId)
    {
        if (!WtsNative.WTSQuerySessionInformation(
                WtsNative.CurrentServer,
                sessionId,
                WtsNative.InfoClass.ClientAddress,
                out var buffer,
                out _)
            || buffer == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var address = Marshal.PtrToStructure<WtsNative.ClientAddress>(buffer);
            return address.Address is null
                ? null
                : SessionMapper.FormatIpv4ClientAddress(unchecked((int)address.AddressFamily), address.Address);
        }
        finally
        {
            WtsNative.WTSFreeMemory(buffer);
        }
    }

    private static HostOperationException Win32(string operation)
        => new(L.Format(
            "wts.win32.failed",
            ("operation", operation),
            ("status", Marshal.GetLastWin32Error())));
}

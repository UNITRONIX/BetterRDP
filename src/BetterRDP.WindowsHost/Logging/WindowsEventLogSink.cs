using System.Diagnostics;
using BetterRDP.Core.Logging;
using BetterRDP.Core.Services;

namespace BetterRDP.WindowsHost.Logging;

/// <summary>
/// Mirrors warnings and errors into the Application event log while the detail stays in the file. The
/// event log is the only channel that works when nobody can log on to read ProgramData, which is the
/// situation a headless service exists for.
/// </summary>
public sealed class WindowsEventLogSink : IAppLog
{
    public const string SourceName = "BetterRDP";
    public const string LogName = "Application";

    public const int WarningEventId = 9001;
    public const int ErrorEventId = 9002;

    private const int MaxMessageLength = 30_000;

    private static readonly object Gate = new();
    private static string? _usableSource;

    private readonly IAppLog _inner;

    public WindowsEventLogSink(IAppLog inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        _inner = inner;
    }

    public string DirectoryPath => _inner.DirectoryPath;

    public void Info(string source, string message) => _inner.Info(source, message);

    public void Warning(string source, string message) => Write(AppLogLevel.Warning, source, message);

    public void Error(string source, string message, Exception? exception = null)
        => Write(AppLogLevel.Error, source, message, exception);

    public void Write(AppLogLevel level, string source, string message, Exception? exception = null)
    {
        _inner.Write(level, source, message, exception);
        if (level == AppLogLevel.Info)
        {
            return;
        }

        var id = level == AppLogLevel.Error ? ErrorEventId : WarningEventId;
        var text = $"{source}: {message}";
        if (exception is not null)
        {
            text = $"{text}{Environment.NewLine}{exception}";
        }

        TryWrite(level == AppLogLevel.Error ? EventLogEntryType.Error : EventLogEntryType.Warning, id, text);
    }

    public IReadOnlyList<string> ReadRecentErrors(int maxEntries = 20) => _inner.ReadRecentErrors(maxEntries);

    /// <summary>
    /// Best effort by design: a broken event log must not stop the service from watching sessions, and
    /// there is nobody in Session 0 to answer an error dialog.
    /// </summary>
    public static bool TryWrite(EventLogEntryType type, int eventId, string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);

        lock (Gate)
        {
            try
            {
                using var log = new EventLog(LogName) { Source = ResolveSource() };
                log.WriteEntry(message.Length > MaxMessageLength ? message[..MaxMessageLength] : message, type, eventId);
                return true;
            }
            catch (Exception exception) when (exception is IOException or InvalidOperationException
                                             or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    private static string ResolveSource()
    {
        if (_usableSource is not null)
        {
            return _usableSource;
        }

        // Creating a source writes the registry and needs elevation, so a Viewer process falls back to
        // the built-in Application source instead of failing every diagnostic write for the session.
        try
        {
            if (!EventLog.SourceExists(SourceName))
            {
                EventLog.CreateEventSource(SourceName, LogName);
            }

            _usableSource = SourceName;
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException
                                          or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        {
            _usableSource = LogName;
        }

        return _usableSource;
    }
}

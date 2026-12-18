using System.Text;
using BetterRDP.Core.Logging;
using BetterRDP.Core.Services;
using BetterRDP.WindowsHost.Storage;

namespace BetterRDP.WindowsHost.Logging;

/// <summary>
/// Daily text log written by the process that owns the prefix, so a service failure and a GUI failure
/// can be told apart in one folder. The shared ProgramData location is what makes the service readable
/// after an upgrade or a profile reset; a process that cannot write there keeps its own log instead of
/// losing diagnostics.
/// </summary>
public sealed class FileAppLog : IAppLog
{
    public const string HostPrefix = "host-";
    public const string ServicePrefix = "service-";

    public static readonly TimeSpan Retention = TimeSpan.FromDays(14);

    private readonly object _gate = new();
    private readonly string _directory;
    private readonly string _prefix;
    private DateTime _lastPrunedOn;

    internal FileAppLog(string directory, string prefix = HostPrefix)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentException.ThrowIfNullOrWhiteSpace(prefix);
        _directory = directory;
        _prefix = prefix;
        DirectoryPath = directory;
    }

    /// <summary>Log written by the interactive app.</summary>
    public static FileAppLog ForHost() => New(HostPrefix);

    /// <summary>Log written by the Session 0 service.</summary>
    public static FileAppLog ForService() => New(ServicePrefix);

    private static FileAppLog New(string prefix)
    {
        ProgramDataLayout.Ensure();
        return new FileAppLog(ResolveDirectory(prefix), prefix);
    }

    public string DirectoryPath { get; }

    public void Info(string source, string message) => Write(AppLogLevel.Info, source, message);

    public void Warning(string source, string message) => Write(AppLogLevel.Warning, source, message);

    public void Error(string source, string message, Exception? exception = null)
        => Write(AppLogLevel.Error, source, message, exception);

    public void Write(AppLogLevel level, string source, string message, Exception? exception = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(message);

        var builder = new StringBuilder();
        builder.Append(DateTimeOffset.Now.ToString("o"));
        builder.Append(" [");
        builder.Append(level);
        builder.Append("] ");
        builder.Append(source);
        builder.Append(": ");
        builder.Append(message.ReplaceLineEndings(" "));
        if (exception is not null)
        {
            builder.AppendLine();
            builder.Append(exception);
        }

        builder.AppendLine();

        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(_directory);
                var path = CurrentLogPath();
                PruneOldLogs(path);
                File.AppendAllText(path, builder.ToString(), Encoding.UTF8);
            }
            catch
            {
                // Logging must never break host operations.
            }
        }
    }

    public IReadOnlyList<string> ReadRecentErrors(int maxEntries = 20)
    {
        if (maxEntries < 1)
        {
            return [];
        }

        lock (_gate)
        {
            try
            {
                if (!Directory.Exists(_directory))
                {
                    return [];
                }

                var files = Directory.GetFiles(_directory, $"{_prefix}*.log")
                    .OrderByDescending(path => path, StringComparer.OrdinalIgnoreCase)
                    .Take(3)
                    .ToArray();
                if (files.Length == 0)
                {
                    return [];
                }

                var errors = new List<string>(maxEntries);
                foreach (var file in files)
                {
                    CollectErrorsFromFile(file, errors, maxEntries);
                    if (errors.Count >= maxEntries)
                    {
                        break;
                    }
                }

                errors.Reverse();
                return errors;
            }
            catch
            {
                return [];
            }
        }
    }

    private string CurrentLogPath()
        => Path.Combine(_directory, $"{_prefix}{DateTime.Now:yyyyMMdd}.log");

    /// <summary>
    /// Runs once a day, on the first write of that day, because a service that logs every tick would
    /// otherwise enumerate the folder on each line.
    /// </summary>
    private void PruneOldLogs(string currentPath)
    {
        var today = DateTime.Today;
        if (_lastPrunedOn == today)
        {
            return;
        }

        _lastPrunedOn = today;
        var cutoff = today - Retention;
        foreach (var file in Directory.EnumerateFiles(_directory, $"{_prefix}*.log"))
        {
            if (string.Equals(file, currentPath, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                if (File.GetLastWriteTime(file) < cutoff)
                {
                    File.Delete(file);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Another process may own the file; the next day tries again.
            }
        }
    }

    private static string ResolveDirectory(string prefix)
    {
        var shared = ProgramDataLayout.LogsDirectory;
        if (ProgramDataLayout.CanWriteTo(shared))
        {
            return shared;
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            ProgramDataLayout.ProductFolderName,
            "logs");
    }

    private static void CollectErrorsFromFile(string path, List<string> errors, int maxEntries)
    {
        var lines = File.ReadAllLines(path);
        for (var i = lines.Length - 1; i >= 0 && errors.Count < maxEntries; i--)
        {
            var line = lines[i];
            if (line.Contains(" [Error] ", StringComparison.Ordinal))
            {
                errors.Add(line);
            }
        }
    }
}

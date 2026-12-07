using System.Text;
using BetterRDP.Core.Logging;
using BetterRDP.Core.Services;

namespace BetterRDP.WindowsHost.Logging;

public sealed class FileAppLog : IAppLog
{
    private readonly object _gate = new();
    private readonly string _directory;

    public FileAppLog()
        : this(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BetterRDP",
            "logs"))
    {
    }

    internal FileAppLog(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = directory;
        DirectoryPath = directory;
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
                File.AppendAllText(CurrentLogPath(), builder.ToString(), Encoding.UTF8);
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

                var files = Directory.GetFiles(_directory, "host-*.log")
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
        => Path.Combine(_directory, $"host-{DateTime.Now:yyyyMMdd}.log");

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

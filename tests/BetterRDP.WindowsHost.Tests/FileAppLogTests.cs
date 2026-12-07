using BetterRDP.Core.Logging;
using BetterRDP.WindowsHost.Logging;

namespace BetterRDP.WindowsHost.Tests;

public sealed class FileAppLogTests
{
    [Fact]
    public void Write_appends_daily_log_and_read_recent_errors()
    {
        var directory = Path.Combine(Path.GetTempPath(), "BetterRDP-FileAppLogTests", Guid.NewGuid().ToString("N"));
        try
        {
            var log = new FileAppLog(directory);
            log.Info("Test", "start");
            log.Error("Test", "boom", new InvalidOperationException("details"));

            var files = Directory.GetFiles(directory, "host-*.log");
            Assert.Single(files);
            var text = File.ReadAllText(files[0]);
            Assert.Contains("[Info] Test: start", text, StringComparison.Ordinal);
            Assert.Contains("[Error] Test: boom", text, StringComparison.Ordinal);
            Assert.Contains("InvalidOperationException", text, StringComparison.Ordinal);

            var recent = log.ReadRecentErrors(5);
            Assert.Single(recent);
            Assert.Contains("[Error] Test: boom", recent[0], StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void Write_survives_logging_failures_when_directory_is_invalid()
    {
        var blockingFile = Path.GetTempFileName();
        try
        {
            var log = new FileAppLog(blockingFile);
            log.Write(AppLogLevel.Error, "Test", "should not throw");
            Assert.Empty(log.ReadRecentErrors());
        }
        finally
        {
            File.Delete(blockingFile);
        }
    }
}

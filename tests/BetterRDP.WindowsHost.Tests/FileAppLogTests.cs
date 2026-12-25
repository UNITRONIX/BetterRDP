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
    public void Prefixes_keep_service_and_gui_lines_apart_and_drop_ancient_files()
    {
        var directory = Path.Combine(Path.GetTempPath(), "BetterRDP-FileAppLogTests", Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(directory);
            var stale = Path.Combine(directory, $"service-{DateTime.Now.AddDays(-40):yyyyMMdd}.log");
            File.WriteAllText(stale, "long gone");
            File.SetLastWriteTime(stale, DateTime.Now.AddDays(-40));

            new FileAppLog(directory, FileAppLog.HostPrefix).Error("Ui", "ui boom");
            var service = new FileAppLog(directory, FileAppLog.ServicePrefix);
            service.Error("Guard", "service boom");

            Assert.False(File.Exists(stale));
            Assert.Single(Directory.GetFiles(directory, "service-*.log"));
            var recent = service.ReadRecentErrors();
            Assert.Contains("[Error] Guard: service boom", Assert.Single(recent), StringComparison.Ordinal);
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

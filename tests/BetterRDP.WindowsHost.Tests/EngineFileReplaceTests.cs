using BetterRDP.Core;
using BetterRDP.WindowsHost.Engine;

namespace BetterRDP.WindowsHost.Tests;

public sealed class EngineFileReplaceTests
{
    [Fact]
    public void CopyIfChanged_skips_when_sha256_matches()
    {
        using var dir = new TempDir();
        var source = Path.Combine(dir.Path, "src.bin");
        var dest = Path.Combine(dir.Path, "dest.bin");
        File.WriteAllText(source, "same-payload");
        File.WriteAllText(dest, "same-payload");
        var destWriteTime = File.GetLastWriteTimeUtc(dest);
        var unlockCalls = 0;

        Thread.Sleep(20);
        EngineFileReplace.CopyIfChanged(source, dest, () => unlockCalls++);

        Assert.Equal(0, unlockCalls);
        Assert.Equal(destWriteTime, File.GetLastWriteTimeUtc(dest));
    }

    [Fact]
    public void CopyIfChanged_overwrites_when_content_differs()
    {
        using var dir = new TempDir();
        var source = Path.Combine(dir.Path, "src.bin");
        var dest = Path.Combine(dir.Path, "dest.bin");
        File.WriteAllText(source, "new");
        File.WriteAllText(dest, "old");
        var unlockCalls = 0;

        EngineFileReplace.CopyIfChanged(source, dest, () => unlockCalls++);

        Assert.Equal(0, unlockCalls);
        Assert.Equal("new", File.ReadAllText(dest));
    }

    [Fact]
    public void CopyIfChanged_creates_destination_when_missing()
    {
        using var dir = new TempDir();
        var nested = Path.Combine(dir.Path, "Engine");
        var source = Path.Combine(dir.Path, "src.bin");
        var dest = Path.Combine(nested, "dest.bin");
        File.WriteAllText(source, "payload");

        EngineFileReplace.CopyIfChanged(source, dest, () => { });

        Assert.Equal("payload", File.ReadAllText(dest));
    }

    [Fact]
    public async Task CopyIfChanged_unlocks_once_then_retries_on_sharing_violation()
    {
        using var dir = new TempDir();
        var source = Path.Combine(dir.Path, "src.bin");
        var dest = Path.Combine(dir.Path, "dest.bin");
        File.WriteAllText(source, "fresh");
        File.WriteAllText(dest, "stale");

        await using var lockStream = new FileStream(
            dest,
            FileMode.Open,
            FileAccess.ReadWrite,
            FileShare.None);

        var unlockCalls = 0;
        await Task.Run(() =>
            EngineFileReplace.CopyIfChanged(source, dest, () =>
            {
                unlockCalls++;
                lockStream.Dispose();
            }));

        Assert.Equal(1, unlockCalls);
        Assert.Equal("fresh", File.ReadAllText(dest));
    }

    [Fact]
    public void CopyIfChanged_throws_polish_host_error_when_still_locked()
    {
        using var dir = new TempDir();
        var source = Path.Combine(dir.Path, "src.bin");
        var dest = Path.Combine(dir.Path, "dest.bin");
        File.WriteAllText(source, "fresh");
        File.WriteAllText(dest, "stale");

        using var lockStream = new FileStream(
            dest,
            FileMode.Open,
            FileAccess.ReadWrite,
            FileShare.None);

        var ex = Assert.Throws<HostOperationException>(() =>
            EngineFileReplace.CopyIfChanged(source, dest, () => { /* still locked */ }));

        Assert.Contains("nadal używany", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(ex.InnerException);
    }

    [Fact]
    public void IsSharingOrLockViolation_detects_message_fallback()
    {
        var io = new IOException("The process cannot access the file because it is being used by another process.");
        Assert.True(EngineFileReplace.IsSharingOrLockViolation(io));
        Assert.False(EngineFileReplace.IsSharingOrLockViolation(new IOException("disk full")));
    }

    private sealed class TempDir : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            "BetterRDP-EngineFileReplace-" + Guid.NewGuid().ToString("N"));

        public TempDir() => Directory.CreateDirectory(Path);

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Path))
                {
                    Directory.Delete(Path, recursive: true);
                }
            }
            catch (IOException)
            {
                // Best-effort cleanup for locked leftovers.
            }
        }
    }
}

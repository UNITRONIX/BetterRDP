using BetterRDP.Core;
using BetterRDP.WindowsHost.Engine;

namespace BetterRDP.WindowsHost.Tests;

public sealed class DiskPatchGuardTests
{
    [Fact]
    public void EnsureNotTermsrvOnDisk_blocks_system32_termsrv()
    {
        var termsrv = TermServiceDllConfig.DefaultTermsrvPath;
        var exception = Assert.Throws<HostOperationException>(
            () => DiskPatchGuard.EnsureNotTermsrvOnDisk(termsrv, "deploy"));

        Assert.Contains("termsrv.dll", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("pamięci", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EnsureNotTermsrvOnDisk_blocks_syswow64_termsrv_name()
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var path = Path.Combine(windows, "SysWOW64", "termsrv.dll");
        Assert.Throws<HostOperationException>(() => DiskPatchGuard.EnsureNotTermsrvOnDisk(path, "inspect"));
    }

    [Fact]
    public void EnsureNotTermsrvOnDisk_allows_engine_payload_path()
    {
        DiskPatchGuard.EnsureNotTermsrvOnDisk(
            @"C:\Program Files\BetterRDP\Engine\BetterRDP.SessionEngine.dll",
            "deploy");
    }

    [Fact]
    public void IsUnderWindowsSystemDirectory_detects_system32()
    {
        var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        Assert.True(DiskPatchGuard.IsUnderWindowsSystemDirectory(Path.Combine(system, "termsrv.dll")));
        Assert.False(DiskPatchGuard.IsUnderWindowsSystemDirectory(
            @"C:\Program Files\BetterRDP\Engine\BetterRDP.SessionEngine.dll"));
    }
}

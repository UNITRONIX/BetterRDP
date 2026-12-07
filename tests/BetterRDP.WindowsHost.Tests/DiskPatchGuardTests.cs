using BetterRDP.Core;
using BetterRDP.WindowsHost.Engine;

namespace BetterRDP.WindowsHost.Tests;

public sealed class DiskPatchGuardTests
{
    [Fact]
    public void EnsureNotTermsrvOnDisk_blocks_system32_termsrv()
    {
        var termsrv = TermServiceDllConfig.DefaultTermsrvPath;
        var ex = Assert.Throws<HostOperationException>(() =>
            DiskPatchGuard.EnsureNotTermsrvOnDisk(termsrv, "test"));
        Assert.Contains("nigdy nie zapisuje", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EnsureNotTermsrvOnDisk_allows_program_files_engine()
    {
        DiskPatchGuard.EnsureNotTermsrvOnDisk(
            @"C:\Program Files\BetterRDP\Engine\BetterRDP.SessionEngine.dll",
            "test");
    }
}

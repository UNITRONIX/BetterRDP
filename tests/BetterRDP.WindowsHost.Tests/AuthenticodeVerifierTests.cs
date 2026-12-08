using BetterRDP.WindowsHost.Engine;

namespace BetterRDP.WindowsHost.Tests;

public class AuthenticodeVerifierTests
{
    [Fact]
    public void Catalog_signed_termsrv_is_trusted()
    {
        var path = Path.Combine(Environment.SystemDirectory, "termsrv.dll");
        if (!File.Exists(path))
        {
            return;
        }

        var result = AuthenticodeVerifier.VerifyFile(path);
        Assert.True(result.Trusted, result.Detail);
        Assert.Contains("catalog", result.Detail, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Unsigned_file_is_not_trusted()
    {
        var path = Path.Combine(Path.GetTempPath(), "betterrdp-unsigned-" + Guid.NewGuid().ToString("N") + ".bin");
        File.WriteAllBytes(path, [0x4D, 0x5A, 0x00, 0x00, 0x01, 0x02, 0x03, 0x04]);
        try
        {
            var result = AuthenticodeVerifier.VerifyFile(path);
            Assert.False(result.Trusted);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

using System.Text;
using BetterRDP.Core;
using BetterRDP.Core.Engine;
using BetterRDP.WindowsHost.Engine;

namespace BetterRDP.WindowsHost.Tests;

public sealed class EngineHardeningTests
{
    [Fact]
    public void EnsureSafeToDeploy_blocks_missing_manifest()
    {
        var dir = CreatePayload(withManifest: false);
        var previous = Environment.GetEnvironmentVariable(EngineHardening.AllowDevEngineWithoutManifestEnv);
        try
        {
            Environment.SetEnvironmentVariable(EngineHardening.AllowDevEngineWithoutManifestEnv, null);
            var ex = Assert.Throws<HostOperationException>(() => EngineHardening.EnsureSafeToDeploy(dir));
            Assert.Contains("Integrity manifest is missing", ex.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Environment.SetEnvironmentVariable(EngineHardening.AllowDevEngineWithoutManifestEnv, previous);
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void EnsureSafeToDeploy_allows_missing_manifest_with_dev_bypass()
    {
        var dir = CreatePayload(withManifest: false);
        var previous = Environment.GetEnvironmentVariable(EngineHardening.AllowDevEngineWithoutManifestEnv);
        try
        {
            Environment.SetEnvironmentVariable(EngineHardening.AllowDevEngineWithoutManifestEnv, "1");
            EngineHardening.EnsureSafeToDeploy(dir);
        }
        finally
        {
            Environment.SetEnvironmentVariable(EngineHardening.AllowDevEngineWithoutManifestEnv, previous);
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void EnsureSafeToDeploy_blocks_invalid_manifest_json()
    {
        var dir = CreatePayload(withManifest: false);
        var previous = Environment.GetEnvironmentVariable(EngineHardening.AllowDevEngineWithoutManifestEnv);
        try
        {
            Environment.SetEnvironmentVariable(EngineHardening.AllowDevEngineWithoutManifestEnv, null);
            File.WriteAllText(Path.Combine(dir, EngineIntegrityManifest.FileName), "{ not-json");
            var ex = Assert.Throws<HostOperationException>(() => EngineHardening.EnsureSafeToDeploy(dir));
            Assert.Contains("Invalid", ex.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Environment.SetEnvironmentVariable(EngineHardening.AllowDevEngineWithoutManifestEnv, previous);
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void EnsureSafeToDeploy_blocks_incomplete_file_set_in_manifest()
    {
        var dir = CreatePayload(withManifest: false);
        var previous = Environment.GetEnvironmentVariable(EngineHardening.AllowDevEngineWithoutManifestEnv);
        try
        {
            Environment.SetEnvironmentVariable(EngineHardening.AllowDevEngineWithoutManifestEnv, null);
            var dllPath = Path.Combine(dir, EngineLayout.DllFileName);
            var dllHash = EngineIntegrityManifest.ComputeFileSha256Hex(dllPath);
            var manifest = EngineIntegrityManifest.Create(
                new Dictionary<string, string>
                {
                    [EngineIntegrityManifest.DllFileName] = dllHash
                },
                requireSignature: false);
            File.WriteAllText(Path.Combine(dir, EngineIntegrityManifest.FileName), manifest.ToJson());

            var ex = Assert.Throws<HostOperationException>(() => EngineHardening.EnsureSafeToDeploy(dir));
            Assert.Contains("exactly", ex.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Environment.SetEnvironmentVariable(EngineHardening.AllowDevEngineWithoutManifestEnv, previous);
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void EnsureSafeToDeploy_accepts_matching_dll_and_ini()
    {
        var dir = CreatePayload(withManifest: true);
        var previous = Environment.GetEnvironmentVariable(EngineHardening.AllowDevEngineWithoutManifestEnv);
        try
        {
            Environment.SetEnvironmentVariable(EngineHardening.AllowDevEngineWithoutManifestEnv, null);
            EngineHardening.EnsureSafeToDeploy(dir);
        }
        finally
        {
            Environment.SetEnvironmentVariable(EngineHardening.AllowDevEngineWithoutManifestEnv, previous);
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void EnsureSafeToDeploy_blocks_sha256_mismatch()
    {
        var dir = CreatePayload(withManifest: true);
        var previous = Environment.GetEnvironmentVariable(EngineHardening.AllowDevEngineWithoutManifestEnv);
        try
        {
            Environment.SetEnvironmentVariable(EngineHardening.AllowDevEngineWithoutManifestEnv, null);
            File.WriteAllBytes(Path.Combine(dir, EngineLayout.DllFileName), Encoding.UTF8.GetBytes("tampered-engine"));
            var ex = Assert.Throws<HostOperationException>(() => EngineHardening.EnsureSafeToDeploy(dir));
            Assert.Contains("SHA-256", ex.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Environment.SetEnvironmentVariable(EngineHardening.AllowDevEngineWithoutManifestEnv, previous);
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void EnsureSafeToDeploy_blocks_requireSignature_without_trusted_signature()
    {
        var dir = CreatePayload(withManifest: false);
        var previousAllow = Environment.GetEnvironmentVariable(EngineHardening.AllowDevEngineWithoutManifestEnv);
        var previousRequire = Environment.GetEnvironmentVariable("BETTERRDP_REQUIRE_SIGNED_ENGINE");
        try
        {
            Environment.SetEnvironmentVariable(EngineHardening.AllowDevEngineWithoutManifestEnv, null);
            Environment.SetEnvironmentVariable("BETTERRDP_REQUIRE_SIGNED_ENGINE", null);

            var dllPath = Path.Combine(dir, EngineLayout.DllFileName);
            var iniPath = Path.Combine(dir, EngineLayout.IniFileName);
            var manifest = EngineIntegrityManifest.Create(
                new Dictionary<string, string>
                {
                    [EngineIntegrityManifest.DllFileName] = EngineIntegrityManifest.ComputeFileSha256Hex(dllPath),
                    [EngineIntegrityManifest.IniFileName] = EngineIntegrityManifest.ComputeFileSha256Hex(iniPath)
                },
                requireSignature: true);
            File.WriteAllText(Path.Combine(dir, EngineIntegrityManifest.FileName), manifest.ToJson());

            var ex = Assert.Throws<HostOperationException>(() => EngineHardening.EnsureSafeToDeploy(dir));
            Assert.Contains("Authenticode", ex.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Environment.SetEnvironmentVariable(EngineHardening.AllowDevEngineWithoutManifestEnv, previousAllow);
            Environment.SetEnvironmentVariable("BETTERRDP_REQUIRE_SIGNED_ENGINE", previousRequire);
            Directory.Delete(dir, recursive: true);
        }
    }

    private static string CreatePayload(bool withManifest)
    {
        var dir = Path.Combine(Path.GetTempPath(), "BetterRDP-harden-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var dllBytes = Encoding.UTF8.GetBytes("engine-dll");
        var iniBytes = Encoding.UTF8.GetBytes("[10.0.0.1]\r\nSingleUserPatch.x64=1\r\n");
        File.WriteAllBytes(Path.Combine(dir, EngineLayout.DllFileName), dllBytes);
        File.WriteAllBytes(Path.Combine(dir, EngineLayout.IniFileName), iniBytes);

        if (withManifest)
        {
            var manifest = EngineIntegrityManifest.Create(
                new Dictionary<string, string>
                {
                    [EngineIntegrityManifest.DllFileName] = EngineIntegrityManifest.ComputeSha256Hex(dllBytes),
                    [EngineIntegrityManifest.IniFileName] = EngineIntegrityManifest.ComputeSha256Hex(iniBytes)
                },
                requireSignature: false);
            File.WriteAllText(Path.Combine(dir, EngineIntegrityManifest.FileName), manifest.ToJson());
        }

        return dir;
    }
}

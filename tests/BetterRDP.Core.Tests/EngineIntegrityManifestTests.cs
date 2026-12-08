using System.Text;
using BetterRDP.Core.Engine;

namespace BetterRDP.Core.Tests;

public sealed class EngineIntegrityManifestTests
{
    [Fact]
    public void VerifyDirectory_trusted_when_hashes_match()
    {
        var dir = CreateTempEngineDir(out var dllBytes, out var iniBytes);
        try
        {
            var manifest = EngineIntegrityManifest.Create(
                new Dictionary<string, string>
                {
                    [EngineIntegrityManifest.DllFileName] = EngineIntegrityManifest.ComputeSha256Hex(dllBytes),
                    [EngineIntegrityManifest.IniFileName] = EngineIntegrityManifest.ComputeSha256Hex(iniBytes)
                },
                requireSignature: false);

            File.WriteAllText(Path.Combine(dir, EngineIntegrityManifest.FileName), manifest.ToJson());
            var loaded = EngineIntegrityManifest.TryLoadFile(Path.Combine(dir, EngineIntegrityManifest.FileName));
            Assert.NotNull(loaded);
            var verdict = loaded!.VerifyDirectory(dir);
            Assert.Equal(EngineIntegrityState.Trusted, verdict.State);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void VerifyDirectory_mismatch_when_file_tampered()
    {
        var dir = CreateTempEngineDir(out var dllBytes, out var iniBytes);
        try
        {
            var manifest = EngineIntegrityManifest.Create(
                new Dictionary<string, string>
                {
                    [EngineIntegrityManifest.DllFileName] = EngineIntegrityManifest.ComputeSha256Hex(dllBytes),
                    [EngineIntegrityManifest.IniFileName] = EngineIntegrityManifest.ComputeSha256Hex(iniBytes)
                },
                requireSignature: false);

            File.WriteAllBytes(Path.Combine(dir, EngineIntegrityManifest.DllFileName), Encoding.UTF8.GetBytes("tampered"));
            var verdict = manifest.VerifyDirectory(dir);
            Assert.Equal(EngineIntegrityState.Mismatch, verdict.State);
            Assert.Contains("Changed engine file", verdict.Detail, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void VerifyDirectory_rejects_missing_required_entry()
    {
        var dir = CreateTempEngineDir(out var dllBytes, out _);
        try
        {
            var manifest = EngineIntegrityManifest.Create(
                new Dictionary<string, string>
                {
                    [EngineIntegrityManifest.DllFileName] = EngineIntegrityManifest.ComputeSha256Hex(dllBytes)
                },
                requireSignature: false);

            var verdict = manifest.VerifyDirectory(dir);
            Assert.Equal(EngineIntegrityState.Invalid, verdict.State);
            Assert.Contains("exactly", verdict.Detail, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void VerifyDirectory_rejects_extra_entry()
    {
        var dir = CreateTempEngineDir(out var dllBytes, out var iniBytes);
        try
        {
            var manifest = EngineIntegrityManifest.Create(
                new Dictionary<string, string>
                {
                    [EngineIntegrityManifest.DllFileName] = EngineIntegrityManifest.ComputeSha256Hex(dllBytes),
                    [EngineIntegrityManifest.IniFileName] = EngineIntegrityManifest.ComputeSha256Hex(iniBytes),
                    ["extra.bin"] = "AA"
                },
                requireSignature: false);

            var verdict = manifest.VerifyDirectory(dir);
            Assert.Equal(EngineIntegrityState.Invalid, verdict.State);
            Assert.Contains("exactly", verdict.Detail, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void VerifyDirectory_rejects_path_traversal_name()
    {
        var dir = CreateTempEngineDir(out var dllBytes, out var iniBytes);
        try
        {
            var manifest = new EngineIntegrityManifest
            {
                SchemaVersion = EngineIntegrityManifest.CurrentSchemaVersion,
                GeneratedUtc = DateTimeOffset.UtcNow,
                Files = new Dictionary<string, EngineIntegrityFileEntry>(StringComparer.OrdinalIgnoreCase)
                {
                    [EngineIntegrityManifest.DllFileName] = new() { Sha256 = EngineIntegrityManifest.ComputeSha256Hex(dllBytes) },
                    ["..\\BetterRDP.SessionEngine.ini"] = new() { Sha256 = EngineIntegrityManifest.ComputeSha256Hex(iniBytes) }
                }
            };

            var verdict = manifest.VerifyDirectory(dir);
            Assert.Equal(EngineIntegrityState.Invalid, verdict.State);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void TryParse_round_trips_requireSignature()
    {
        var json = """
            {
              "schemaVersion": 1,
              "generatedUtc": "2026-12-07T00:00:00Z",
              "requireSignature": true,
              "files": {
                "BetterRDP.SessionEngine.dll": { "sha256": "AA" },
                "BetterRDP.SessionEngine.ini": { "sha256": "BB" }
              }
            }
            """;
        var manifest = EngineIntegrityManifest.TryParse(json);
        Assert.NotNull(manifest);
        Assert.True(manifest!.RequireSignature);
        Assert.Equal(2, manifest.Files.Count);
    }

    private static string CreateTempEngineDir(out byte[] dllBytes, out byte[] iniBytes)
    {
        var dir = Path.Combine(Path.GetTempPath(), "BetterRDP-integrity-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        dllBytes = Encoding.UTF8.GetBytes("dll-payload");
        iniBytes = Encoding.UTF8.GetBytes("[10.0.0.1]\r\nSingleUserPatch.x64=1\r\n");
        File.WriteAllBytes(Path.Combine(dir, EngineIntegrityManifest.DllFileName), dllBytes);
        File.WriteAllBytes(Path.Combine(dir, EngineIntegrityManifest.IniFileName), iniBytes);
        return dir;
    }
}

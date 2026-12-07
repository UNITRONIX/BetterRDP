using BetterRDP.Core.Engine;

namespace BetterRDP.Core.Tests;

public sealed class EngineIntegrityManifestTests
{
    [Fact]
    public void Create_and_parse_round_trip()
    {
        var created = EngineIntegrityManifest.Create(
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["BetterRDP.SessionEngine.dll"] = "AA",
                ["BetterRDP.SessionEngine.ini"] = "BB"
            },
            requireSignature: true,
            generatedUtc: DateTimeOffset.Parse("2026-03-01T12:00:00Z"));

        var parsed = EngineIntegrityManifest.TryParse(created.ToJson());
        Assert.NotNull(parsed);
        Assert.True(parsed!.RequireSignature);
        Assert.Equal(2, parsed.Files.Count);
        Assert.Equal("AA", parsed.Files["BetterRDP.SessionEngine.dll"].Sha256);
    }

    [Fact]
    public void TryParse_rejects_empty_or_invalid_json()
    {
        Assert.Null(EngineIntegrityManifest.TryParse(""));
        Assert.Null(EngineIntegrityManifest.TryParse("{not-json"));
        Assert.Null(EngineIntegrityManifest.TryParse("""{"schemaVersion":1,"files":{}}"""));
    }

    [Fact]
    public void VerifyDirectory_trusted_when_hashes_match()
    {
        var dir = Path.Combine(Path.GetTempPath(), "BetterRDP-integrity-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var dllBytes = "dll-payload"u8.ToArray();
            var iniBytes = "[10.0.1.1]\r\n"u8.ToArray();
            File.WriteAllBytes(Path.Combine(dir, "a.dll"), dllBytes);
            File.WriteAllBytes(Path.Combine(dir, "a.ini"), iniBytes);

            var manifest = EngineIntegrityManifest.Create(
                new Dictionary<string, string>
                {
                    ["a.dll"] = EngineIntegrityManifest.ComputeSha256Hex(dllBytes),
                    ["a.ini"] = EngineIntegrityManifest.ComputeSha256Hex(iniBytes)
                },
                requireSignature: false);

            var verdict = manifest.VerifyDirectory(dir);
            Assert.Equal(EngineIntegrityState.Trusted, verdict.State);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void VerifyDirectory_mismatch_when_file_changed()
    {
        var dir = Path.Combine(Path.GetTempPath(), "BetterRDP-integrity-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "a.dll"), "original");
            var manifest = EngineIntegrityManifest.Create(
                new Dictionary<string, string>
                {
                    ["a.dll"] = EngineIntegrityManifest.ComputeSha256Hex("different"u8.ToArray())
                },
                requireSignature: false);

            var verdict = manifest.VerifyDirectory(dir);
            Assert.Equal(EngineIntegrityState.Mismatch, verdict.State);
            Assert.Contains("a.dll", verdict.Detail, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void VerifyDirectory_mismatch_when_file_missing()
    {
        var dir = Path.Combine(Path.GetTempPath(), "BetterRDP-integrity-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var manifest = EngineIntegrityManifest.Create(
                new Dictionary<string, string> { ["missing.dll"] = "00" },
                requireSignature: false);

            Assert.Equal(EngineIntegrityState.Mismatch, manifest.VerifyDirectory(dir).State);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}

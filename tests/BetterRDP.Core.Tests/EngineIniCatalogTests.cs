using BetterRDP.Core.Engine;

namespace BetterRDP.Core.Tests;

public sealed class EngineIniCatalogTests
{
    [Fact]
    public void Parse_collects_version_sections_and_skips_main()
    {
        const string ini = """
            [Main]
            LogLevel=1

            [10.0.22621.1]
            SingleUserPatch.x64=1

            [SLPolicy]
            TerminalServices=1

            [10.0.26100.1]
            DefPolicyPatch.x64=1
            """;

        var catalog = EngineIniCatalog.Parse(ini);
        Assert.Equal(2, catalog.BuildCount);
        Assert.True(catalog.Supports("10.0.22621.1"));
        Assert.True(catalog.Supports("10.0.26100.1"));
        Assert.False(catalog.Supports("10.0.19041.1"));
    }

    [Fact]
    public void Supports_matches_patch_family_range_and_not_neighbors()
    {
        const string ini = """
            [Patch.DefPolicy.19041]
            MinFileVersion=10.0.19041.0
            MaxFileVersion=10.0.19045.65535
            DefPolicyPatch.x64=1

            [Patch.DefPolicy.26100]
            MinFileVersion=10.0.26100.0
            MaxFileVersion=10.0.26100.65535
            DefPolicyPatch.x64=1

            [10.0.22621.1]
            SingleUserPatch.x64=1
            """;

        var catalog = EngineIniCatalog.Parse(ini);
        Assert.True(catalog.Supports("10.0.19041.1"));
        Assert.True(catalog.Supports("10.0.19045.3570"));
        Assert.True(catalog.Supports("10.0.26100.9818"));
        Assert.True(catalog.Supports("10.0.22621.1"));
        Assert.False(catalog.Supports("10.0.18362.1"));
        Assert.False(catalog.Supports("10.0.26200.1"));
        Assert.Equal(1, catalog.BuildCount);
        Assert.Equal(2, catalog.Families.Count);
    }

    [Fact]
    public void Supports_is_case_insensitive_on_version()
    {
        var catalog = EngineIniCatalog.Parse("[10.0.1.1]\r\nSingleUserPatch.x64=1\r\n");
        Assert.True(catalog.Supports("10.0.1.1"));
    }

    [Fact]
    public void Supports_26100_8115_exact_family_beside_legacy_26100_family()
    {
        const string ini = """
            [Patch.DefPolicy.26100]
            MinFileVersion=10.0.26100.0
            MaxFileVersion=10.0.26100.65535
            DefPolicyPatch.x64=1
            DefPolicyPattern.x64=44 8B 87 3C 06 00 00 44 8B 8F 38 06 00 00 45 3B C1 75 14
            DefPolicyOld.x64=448B873C060000448B8F38060000453BC17514
            DefPolicyCode.x64=448B873C060000448B8F38060000453BC1EB14

            [Patch.DefPolicy.26100.8115]
            MinFileVersion=10.0.26100.8115
            MaxFileVersion=10.0.26100.8115
            DefPolicyPatch.x64=1
            DefPolicyPattern.x64=8B 81 38 06 00 00 39 81 3C 06 00 00 75 16
            DefPolicyOld.x64=8B813806000039813C0600007516
            DefPolicyCode.x64=8B813806000039813C060000EB16
            """;

        var catalog = EngineIniCatalog.Parse(ini);
        var exact = Assert.Single(catalog.Families, f => f.Name == "Patch.DefPolicy.26100.8115");
        Assert.True(exact.Contains("10.0.26100.8115"));
        Assert.False(exact.Contains("10.0.26100.8116"));
        Assert.False(exact.Contains("10.0.26100.9818"));
        Assert.Equal(2, catalog.Families.Count);
        Assert.True(catalog.Supports("10.0.26100.8115"));
        Assert.True(catalog.Supports("10.0.26100.9818"));
    }

    [Fact]
    public void Shipped_ini_declares_measured_26100_8115_family()
    {
        var path = FindRepoIni();
        Assert.NotNull(path);
        var text = File.ReadAllText(path!);
        Assert.Contains("[Patch.DefPolicy.26100.8115]", text);
        Assert.Contains("DefPolicyPattern.x64=8B 81 38 06 00 00 39 81 3C 06 00 00 75 16", text);
        Assert.Contains("DefPolicyOld.x64=8B813806000039813C0600007516", text);
        Assert.Contains("DefPolicyCode.x64=8B813806000039813C060000EB16", text);
        Assert.True(text.IndexOf("[Patch.DefPolicy.26100.8115]", StringComparison.Ordinal)
                    > text.IndexOf("[Patch.DefPolicy.26100]", StringComparison.Ordinal));

        var catalog = EngineIniCatalog.Parse(text);
        var exact = Assert.Single(catalog.Families, f => f.Name == "Patch.DefPolicy.26100.8115");
        Assert.True(exact.Contains("10.0.26100.8115"));
        Assert.False(exact.Contains("10.0.26100.9818"));
    }

    private static string? FindRepoIni()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(
                directory.FullName,
                "native",
                "BetterRDP.SessionEngine",
                "BetterRDP.SessionEngine.ini");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        return null;
    }
}

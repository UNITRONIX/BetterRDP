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
}

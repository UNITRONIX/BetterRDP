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
    public void Supports_is_case_insensitive_on_version()
    {
        var catalog = EngineIniCatalog.Parse("[10.0.1.1]\r\nSingleUserPatch.x64=1\r\n");
        Assert.True(catalog.Supports("10.0.1.1"));
    }
}

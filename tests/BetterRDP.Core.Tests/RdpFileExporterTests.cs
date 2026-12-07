using BetterRDP.Core.Models;
using BetterRDP.Core.Sessions;

namespace BetterRDP.Core.Tests;

public sealed class RdpFileExporterTests
{
    private readonly RdpFileExporter _exporter = new();

    [Fact]
    public void BuildRdpFile_prompts_for_credentials_and_omits_secrets()
    {
        var file = _exporter.BuildRdpFile(new ConnectionProfile("workstation", 3390));

        Assert.Contains("full address:s:workstation", file);
        Assert.Contains("server port:i:3390", file);
        Assert.Contains("prompt for credentials:i:1", file);
        Assert.DoesNotContain("password", file, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildMstscCommand_omits_default_port_and_includes_custom_port()
    {
        Assert.Equal("mstsc /v:host", _exporter.BuildMstscCommand(new ConnectionProfile("host", 3389)));
        Assert.Equal("mstsc /v:host:3391", _exporter.BuildMstscCommand(new ConnectionProfile(" host ", 3391)));
    }

    [Fact]
    public void BuildRdpFile_rejects_empty_host()
        => Assert.Throws<ArgumentException>(() => _exporter.BuildRdpFile(new ConnectionProfile("  ", 3389)));

    [Fact]
    public void BuildRdpFile_rejects_host_with_cr_or_lf()
    {
        Assert.Throws<ArgumentException>(() => _exporter.BuildRdpFile(new ConnectionProfile("host\rname", 3389)));
        Assert.Throws<ArgumentException>(() => _exporter.BuildRdpFile(new ConnectionProfile("host\nname", 3389)));
    }

    [Fact]
    public void BuildRdpFile_accepts_normal_host()
    {
        var file = _exporter.BuildRdpFile(new ConnectionProfile("office-pc", 3389));
        Assert.Contains("full address:s:office-pc", file);
    }
}


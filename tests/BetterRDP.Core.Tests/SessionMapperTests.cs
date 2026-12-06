using BetterRDP.Core.Models;
using BetterRDP.Core.Sessions;

namespace BetterRDP.Core.Tests;

public sealed class SessionMapperTests
{
    [Theory]
    [InlineData(0, SessionConnectState.Active)]
    [InlineData(4, SessionConnectState.Disconnected)]
    [InlineData(6, SessionConnectState.Listen)]
    [InlineData(99, SessionConnectState.Unknown)]
    public void MapState_matches_wts_codes(int code, SessionConnectState expected)
        => Assert.Equal(expected, SessionMapper.MapState(code));

    [Fact]
    public void MapProtocol_prefers_client_protocol_type()
    {
        Assert.Equal(SessionProtocol.Console, SessionMapper.MapProtocol(0, "RDP-Tcp"));
        Assert.Equal(SessionProtocol.Rdp, SessionMapper.MapProtocol(2, "Console"));
        Assert.Equal(SessionProtocol.Console, SessionMapper.MapProtocol(null, "Console"));
        Assert.Equal(SessionProtocol.Rdp, SessionMapper.MapProtocol(null, "RDP-Tcp#1"));
        Assert.Equal(SessionProtocol.Other, SessionMapper.MapProtocol(null, "Services"));
    }

    [Fact]
    public void FormatIpv4ClientAddress_reads_bytes_after_port()
    {
        byte[] address = [0, 0, 192, 168, 1, 20];
        Assert.Equal("192.168.1.20", SessionMapper.FormatIpv4ClientAddress(2, address));
        Assert.Null(SessionMapper.FormatIpv4ClientAddress(2, new byte[] { 0, 0, 0, 0, 0, 0 }));
        Assert.Null(SessionMapper.FormatIpv4ClientAddress(23, address));
    }
}

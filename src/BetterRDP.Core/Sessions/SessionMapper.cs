using BetterRDP.Core.Models;

namespace BetterRDP.Core.Sessions;

public static class SessionMapper
{
    public static SessionConnectState MapState(int wtsState) => wtsState switch
    {
        0 => SessionConnectState.Active,
        1 => SessionConnectState.Connected,
        2 => SessionConnectState.ConnectQuery,
        3 => SessionConnectState.Shadow,
        4 => SessionConnectState.Disconnected,
        5 => SessionConnectState.Idle,
        6 => SessionConnectState.Listen,
        7 => SessionConnectState.Reset,
        8 => SessionConnectState.Down,
        9 => SessionConnectState.Init,
        _ => SessionConnectState.Unknown
    };

    public static SessionProtocol MapProtocol(int? clientProtocolType, string? winStationName)
    {
        // WTSClientProtocolType: 0 = console, 2 = RDP.
        if (clientProtocolType == 0)
        {
            return SessionProtocol.Console;
        }

        if (clientProtocolType == 2)
        {
            return SessionProtocol.Rdp;
        }

        if (string.Equals(winStationName, "Console", StringComparison.OrdinalIgnoreCase))
        {
            return SessionProtocol.Console;
        }

        if (winStationName is not null && winStationName.StartsWith("RDP", StringComparison.OrdinalIgnoreCase))
        {
            return SessionProtocol.Rdp;
        }

        return SessionProtocol.Other;
    }

    public static bool ShouldDisplay(SessionConnectState state)
        => state is not (SessionConnectState.Listen or SessionConnectState.Idle);

    public static string? FormatIpv4ClientAddress(int addressFamily, ReadOnlySpan<byte> address)
    {
        const int afInet = 2;
        if (addressFamily != afInet || address.Length < 6)
        {
            return null;
        }

        if (address[2] == 0 && address[3] == 0 && address[4] == 0 && address[5] == 0)
        {
            return null;
        }

        return $"{address[2]}.{address[3]}.{address[4]}.{address[5]}";
    }
}

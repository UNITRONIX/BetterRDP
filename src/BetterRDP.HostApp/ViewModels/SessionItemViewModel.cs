using BetterRDP.Core.Models;

namespace BetterRDP.HostApp.ViewModels;

public sealed class SessionItemViewModel
{
    public SessionItemViewModel(HostSession session)
    {
        SessionId = session.SessionId;
        Protocol = session.Protocol;
        State = session.State;
        IsCurrent = session.IsCurrent;
        UserName = FormatUser(session);
        ProtocolLabel = session.Protocol switch
        {
            SessionProtocol.Console => L.Get("sessions.protocol.local"),
            SessionProtocol.Rdp => L.Get("sessions.protocol.remote"),
            _ => L.Get("sessions.protocol.other")
        };
        StateLabel = session.State switch
        {
            SessionConnectState.Active => L.Get("sessions.state.active"),
            SessionConnectState.Connected => L.Get("sessions.state.connected"),
            SessionConnectState.ConnectQuery => L.Get("sessions.state.connecting"),
            SessionConnectState.Shadow => L.Get("sessions.state.shadow"),
            SessionConnectState.Disconnected => L.Get("sessions.state.disconnected"),
            SessionConnectState.Reset => L.Get("sessions.state.reset"),
            SessionConnectState.Down => L.Get("sessions.state.down"),
            SessionConnectState.Init => L.Get("sessions.state.init"),
            _ => L.Get("common.unknown")
        };
        Detail = FormatDetail(session);
        CanDisconnect = session.Protocol == SessionProtocol.Rdp
            && session.State is SessionConnectState.Active or SessionConnectState.Connected or SessionConnectState.Shadow;
        CanMessage = session.State is SessionConnectState.Active or SessionConnectState.Connected;
    }

    public int SessionId { get; }

    public SessionProtocol Protocol { get; }

    public SessionConnectState State { get; }

    public bool IsCurrent { get; }

    public string UserName { get; }

    public string ProtocolLabel { get; }

    public string StateLabel { get; }

    public string Detail { get; }

    public bool CanDisconnect { get; }

    public bool CanMessage { get; }

    private static string FormatUser(HostSession session)
    {
        if (string.IsNullOrWhiteSpace(session.UserName))
        {
            if (session.Protocol == SessionProtocol.Rdp
                && session.State is SessionConnectState.Connected
                    or SessionConnectState.ConnectQuery
                    or SessionConnectState.Init)
            {
                return L.Get("sessions.user.signing");
            }

            return L.Get("sessions.user.none");
        }

        if (string.IsNullOrWhiteSpace(session.Domain)
            || session.Domain.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase))
        {
            return session.UserName;
        }

        return $"{session.Domain}\\{session.UserName}";
    }

    private static string FormatDetail(HostSession session)
    {
        var parts = new List<string> { L.Format("sessions.detail.id", ("id", session.SessionId)) };
        if (!string.IsNullOrWhiteSpace(session.ClientName))
        {
            parts.Add(session.ClientName);
        }

        if (!string.IsNullOrWhiteSpace(session.ClientAddress))
        {
            parts.Add(session.ClientAddress);
        }
        else if (session.Protocol == SessionProtocol.Console)
        {
            parts.Add(L.Get("sessions.detail.localsession"));
        }

        return string.Join(" · ", parts);
    }
}

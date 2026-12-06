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
            SessionProtocol.Console => "Konsola",
            SessionProtocol.Rdp => "Pulpit zdalny",
            _ => "Inna sesja"
        };
        StateLabel = session.State switch
        {
            SessionConnectState.Active => "Aktywna",
            SessionConnectState.Connected => "Połączona",
            SessionConnectState.ConnectQuery => "Łączenie",
            SessionConnectState.Shadow => "Podgląd",
            SessionConnectState.Disconnected => "Rozłączona",
            SessionConnectState.Reset => "Reset",
            SessionConnectState.Down => "Wyłączona",
            SessionConnectState.Init => "Inicjalizacja",
            _ => "Nieznany"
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
            return "(brak użytkownika)";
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
        var parts = new List<string> { $"Id {session.SessionId}" };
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
            parts.Add("lokalny pulpit");
        }

        return string.Join(" · ", parts);
    }
}

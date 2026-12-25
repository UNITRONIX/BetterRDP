using BetterRDP.Core.Connector;
using Devolutions.IronRdp;

namespace BetterRDP.Connector;

public static class RdpErrorMapper
{
    public static string MapException(Exception exception, bool connecting)
    {
        if (exception is RdpBridgeException bridge) return bridge.Code;
        if (exception is OperationCanceledException) return ConnectorErrorCodes.RdpUnavailable;

        var typeName = exception.GetType().Name;
        string? kind = null;
        string? ironText = null;
        if (exception is IronRdpException ironException)
        {
            kind = ironException.Inner?.Kind.ToString();
            ironText = ironException.Inner?.ToDisplay();
        }

        var text = string.Join(' ', new[]
        {
            exception.Message,
            ironText,
            exception.InnerException?.Message,
            typeName
        }.Where(part => !string.IsNullOrWhiteSpace(part)));

        if (exception is IronRdpLibException libException)
        {
            kind = libException.ErrorType.ToString();
        }

        return MapMessage(text, kind, connecting);
    }

    public static string MapMessage(string? text, string? kind, bool connecting)
    {
        var lower = (text ?? string.Empty).ToLowerInvariant();

        if (ContainsAny(lower,
                "status_account_locked_out", "status_account_disabled", "status_password_expired",
                "status_password_must_change", "status_account_expired", "status_logon_hours_violation",
                "status_account_restriction", "status_logon_type_not_granted", "status_invalid_workstation",
                "status_no_logon_servers", "status_not_granted",
                "0xc0000234", "0xc0000072", "0xc0000071", "0xc0000224", "0xc0000193",
                "0xc000006f", "0xc000006e", "0xc000015b", "0xc0000070", "0xc000005e",
                "0xc0000022"))
        {
            return ConnectorErrorCodes.AccountUnavailable;
        }

        if (ContainsAny(lower,
                "status_logon_failure", "status_wrong_password", "status_no_such_user",
                "0xc000006d", "0xc000006a", "0xc0000064",
                "invalidtoken", "invalid_token", "logon_failure", "logon denied", "logon_denied",
                "authentication failed", "credssp authentication", "wrong password"))
        {
            return ConnectorErrorCodes.InvalidCredentials;
        }

        if (ContainsAny(lower,
                "connectionfailed", "cannotresolvedns", "connection refused", "connection reset",
                "timed out", "timeout", "eof", "end of file", "broken pipe", "unreachable",
                "no route to host", "socket", "tls", "certificate", "handshake", "negotiation",
                "server redirected", "serverredirected"))
        {
            return connecting ? ConnectorErrorCodes.RdpUnavailable : ConnectorErrorCodes.SessionFailed;
        }

        if (string.Equals(kind, nameof(IronRdpErrorKind.CredsspError), StringComparison.OrdinalIgnoreCase))
            return connecting ? ConnectorErrorCodes.InvalidCredentials : ConnectorErrorCodes.SessionFailed;

        if (string.Equals(kind, nameof(IronRdpErrorKind.Io), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(kind, nameof(IronRdpLibExceptionType.ConnectionFailed), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(kind, nameof(IronRdpLibExceptionType.CannotResolveDns), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(kind, nameof(IronRdpLibExceptionType.EndOfFile), StringComparison.OrdinalIgnoreCase))
        {
            return connecting ? ConnectorErrorCodes.RdpUnavailable : ConnectorErrorCodes.SessionFailed;
        }

        if (connecting && string.Equals(kind, nameof(IronRdpErrorKind.AccessDenied), StringComparison.OrdinalIgnoreCase))
            return ConnectorErrorCodes.AccountUnavailable;

        if (ContainsAny(lower, "accessdenied", "access denied"))
            return ConnectorErrorCodes.AccountUnavailable;

        return connecting ? ConnectorErrorCodes.RdpUnavailable : ConnectorErrorCodes.SessionFailed;
    }

    private static bool ContainsAny(string text, params string[] needles)
    {
        foreach (var needle in needles)
        {
            if (text.Contains(needle, StringComparison.Ordinal))
                return true;
        }
        return false;
    }
}

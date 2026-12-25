using System.Globalization;
using BetterRDP.Core.Models;

namespace BetterRDP.Core.Safety;

public enum SessionOperation
{
    Disconnect,
    Logoff
}

public enum SafetyGate
{
    Allow,
    SoftConfirm,
    TypedConfirm,
    Block
}

public sealed record SafetyContext(
    SessionOperation Operation,
    HostSession Session,
    int AttachedRdpCount,
    bool IsConsoleSession,
    bool IsOperatorSession,
    bool IsProtected);

public sealed record SafetyVerdict(SafetyGate Gate, string ReasonKey)
{
    public bool Blocked => Gate == SafetyGate.Block;

    public bool RequiresTypedInput => Gate == SafetyGate.TypedConfirm;
}

/// <summary>
/// Single source of truth for what the operator may do to a session, used by the card buttons and
/// by the service before it acts on a policy. Blocking is reserved for the two cases where the
/// victim is the operator themselves; everything dangerous asks for the account name instead,
/// because a blocked button only pushes an admin to Task Manager and past the audit trail.
/// </summary>
public static class SessionSafetyPolicy
{
    public static readonly TimeSpan ActiveWorkWindow = TimeSpan.FromMinutes(5);

    public const string ReasonOwnSession = "safety.block.ownSession";
    public const string ReasonConsole = "safety.block.console";
    public const string ReasonProtected = "safety.confirm.protected";
    public const string ReasonActiveWork = "safety.confirm.activeWork";
    public const string ReasonLastSession = "safety.confirm.lastSession";
    public const string ReasonLogoff = "safety.confirm.logoff";
    public const string ReasonDisconnect = "safety.confirm.disconnect";

    public static SafetyVerdict Evaluate(SafetyContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var session = context.Session;

        if (context.IsOperatorSession)
        {
            return new SafetyVerdict(SafetyGate.Block, ReasonOwnSession);
        }

        if (context.IsConsoleSession || session.Protocol == SessionProtocol.Console)
        {
            return new SafetyVerdict(SafetyGate.Block, ReasonConsole);
        }

        if (context.IsProtected)
        {
            return new SafetyVerdict(SafetyGate.TypedConfirm, ReasonProtected);
        }

        if (context.Operation == SessionOperation.Disconnect)
        {
            return new SafetyVerdict(SafetyGate.SoftConfirm, ReasonDisconnect);
        }

        if (session.IsAttached && session.IdleFor is { } idle && idle < ActiveWorkWindow)
        {
            return new SafetyVerdict(SafetyGate.TypedConfirm, ReasonActiveWork);
        }

        if (session.IsAttached && context.AttachedRdpCount <= 1)
        {
            return new SafetyVerdict(SafetyGate.TypedConfirm, ReasonLastSession);
        }

        return new SafetyVerdict(SafetyGate.SoftConfirm, ReasonLogoff);
    }

    /// <summary>The text the operator must type. Target-specific so a stuck Enter cannot repeat it.</summary>
    public static string ExpectedInput(SafetyContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var user = context.Session.UserName.Trim();
        return user.Length == 0 ? context.Session.SessionId.ToString() : user;
    }
}

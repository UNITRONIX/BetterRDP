using BetterRDP.Core.Models;
using BetterRDP.Core.Safety;

namespace BetterRDP.Core.Tests;

public sealed class SessionSafetyPolicyTests
{
    [Theory]
    [InlineData(SessionOperation.Disconnect)]
    [InlineData(SessionOperation.Logoff)]
    public void The_operators_own_session_is_blocked_whatever_they_ask_for(SessionOperation operation)
    {
        var verdict = SessionSafetyPolicy.Evaluate(Context(operation, isOperatorSession: true));

        Assert.Equal(SafetyGate.Block, verdict.Gate);
        Assert.Equal(SessionSafetyPolicy.ReasonOwnSession, verdict.ReasonKey);
        Assert.True(verdict.Blocked);
    }

    [Fact]
    public void The_console_session_is_blocked_even_for_a_disconnect()
    {
        var verdict = SessionSafetyPolicy.Evaluate(Context(SessionOperation.Disconnect, isConsoleSession: true));

        Assert.Equal(SafetyGate.Block, verdict.Gate);
        Assert.Equal(SessionSafetyPolicy.ReasonConsole, verdict.ReasonKey);
    }

    [Fact]
    public void A_console_protocol_session_is_blocked_without_being_told_so()
    {
        var session = new HostSession(
            1, "system", null, SessionConnectState.Active, SessionProtocol.Console, null, null, "Console", true);
        var verdict = SessionSafetyPolicy.Evaluate(new SafetyContext(SessionOperation.Logoff, session, 2, false, false, false));

        Assert.Equal(SafetyGate.Block, verdict.Gate);
    }

    [Fact]
    public void A_protected_account_needs_its_name_typed_even_for_a_disconnect()
    {
        var verdict = SessionSafetyPolicy.Evaluate(Context(SessionOperation.Disconnect, isProtected: true));

        Assert.Equal(SafetyGate.TypedConfirm, verdict.Gate);
        Assert.Equal(SessionSafetyPolicy.ReasonProtected, verdict.ReasonKey);
        Assert.True(verdict.RequiresTypedInput);
    }

    [Fact]
    public void A_plain_disconnect_only_asks_for_confirmation()
    {
        var verdict = SessionSafetyPolicy.Evaluate(Context(SessionOperation.Disconnect));

        Assert.Equal(SafetyGate.SoftConfirm, verdict.Gate);
        Assert.Equal(SessionSafetyPolicy.ReasonDisconnect, verdict.ReasonKey);
    }

    [Fact]
    public void Logging_off_somebody_who_is_working_needs_their_name()
    {
        var session = Session(TimeSpan.FromMinutes(2));
        var verdict = SessionSafetyPolicy.Evaluate(new SafetyContext(SessionOperation.Logoff, session, 3, false, false, false));

        Assert.Equal(SafetyGate.TypedConfirm, verdict.Gate);
        Assert.Equal(SessionSafetyPolicy.ReasonActiveWork, verdict.ReasonKey);
    }

    [Fact]
    public void Logging_off_the_only_attached_session_needs_their_name()
    {
        var session = Session(TimeSpan.FromMinutes(40));
        var verdict = SessionSafetyPolicy.Evaluate(new SafetyContext(SessionOperation.Logoff, session, 1, false, false, false));

        Assert.Equal(SafetyGate.TypedConfirm, verdict.Gate);
        Assert.Equal(SessionSafetyPolicy.ReasonLastSession, verdict.ReasonKey);
    }

    [Fact]
    public void Logging_off_an_idle_session_among_several_is_a_plain_confirmation()
    {
        var session = Session(TimeSpan.FromMinutes(40));
        var verdict = SessionSafetyPolicy.Evaluate(new SafetyContext(SessionOperation.Logoff, session, 2, false, false, false));

        Assert.Equal(SafetyGate.SoftConfirm, verdict.Gate);
        Assert.Equal(SessionSafetyPolicy.ReasonLogoff, verdict.ReasonKey);
    }

    [Fact]
    public void A_detached_session_can_be_logged_off_without_the_name_ritual()
    {
        var session = new HostSession(
            6, "bo", null, SessionConnectState.Disconnected, SessionProtocol.Rdp, "LAPTOP", null, "RDP-Tcp#6", false,
            IdleFor: TimeSpan.FromMinutes(1));
        var verdict = SessionSafetyPolicy.Evaluate(new SafetyContext(SessionOperation.Logoff, session, 0, false, false, false));

        Assert.Equal(SafetyGate.SoftConfirm, verdict.Gate);
    }

    [Fact]
    public void Own_session_beats_every_other_reason()
    {
        var verdict = SessionSafetyPolicy.Evaluate(
            Context(SessionOperation.Logoff, isConsoleSession: true, isOperatorSession: true, isProtected: true));
        Assert.Equal(SessionSafetyPolicy.ReasonOwnSession, verdict.ReasonKey);
    }

    [Fact]
    public void Expected_input_is_the_target_name_and_falls_back_to_the_session_id()
    {
        var context = Context(SessionOperation.Logoff);
        Assert.Equal("anna", SessionSafetyPolicy.ExpectedInput(context));

        var unnamed = new SafetyContext(
            SessionOperation.Logoff,
            new HostSession(9, "", null, SessionConnectState.Active, SessionProtocol.Rdp, null, null, "RDP-Tcp#9", false),
            3,
            false,
            false,
            false);
        Assert.Equal("9", SessionSafetyPolicy.ExpectedInput(unnamed));
    }

    private static SafetyContext Context(
        SessionOperation operation,
        bool isConsoleSession = false,
        bool isOperatorSession = false,
        bool isProtected = false)
        => new(operation, Session(TimeSpan.FromMinutes(40)), 3, isConsoleSession, isOperatorSession, isProtected);

    private static HostSession Session(TimeSpan idle)
        => new(
            4,
            "anna",
            null,
            SessionConnectState.Active,
            SessionProtocol.Rdp,
            "LAPTOP",
            "10.0.0.8",
            "RDP-Tcp#4",
            false,
            IdleFor: idle);
}

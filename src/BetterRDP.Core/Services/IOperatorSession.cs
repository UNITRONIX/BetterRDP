namespace BetterRDP.Core.Services;

public enum AppAccessMode
{
    Viewer,
    Operator
}

/// <summary>
/// In-app Operator lock. Process may already be elevated; mutacje UI wymagają
/// osobnego odblokowania (CredUI) i wygasają po bezczynności.
/// </summary>
public interface IOperatorSession
{
    AppAccessMode Mode { get; }

    bool IsOperator { get; }

    TimeSpan IdleTimeout { get; }

    event EventHandler? ModeChanged;

    /// <summary>Prompts for Windows credentials and unlocks Operator on success.</summary>
    Task<bool> TryUnlockAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// True when this process already runs elevated as a local Administrator
    /// (fallback unlock when CredUI/LogonUser cannot complete, e.g. password-must-change).
    /// </summary>
    bool CanUnlockBecauseProcessIsElevated { get; }

    /// <summary>
    /// Unlocks Operator without CredUI when <see cref="CanUnlockBecauseProcessIsElevated"/> is true.
    /// </summary>
    void UnlockElevatedSession();

    void Lock();

    /// <summary>Resets the idle timer while Operator is active.</summary>
    void NoteActivity();

    /// <summary>Throws <see cref="HostOperationException"/> when not in Operator mode.</summary>
    void EnsureOperator();
}

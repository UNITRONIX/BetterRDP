using System.Security.Principal;
using BetterRDP.Core;
using BetterRDP.Core.Services;

namespace BetterRDP.WindowsHost.Security;

public sealed class OperatorSessionService : IOperatorSession, IDisposable
{
    public static readonly TimeSpan DefaultIdleTimeout = TimeSpan.FromMinutes(10);

    private readonly object _gate = new();
    private readonly System.Threading.Timer _idleTimer;
    private AppAccessMode _mode = AppAccessMode.Viewer;
    private DateTime _lastActivityUtc = DateTime.UtcNow;

    /// <summary>Optional owner HWND for CredUI; set by the shell when the main window is ready.</summary>
    public IntPtr OwnerHwnd { get; set; }

    public OperatorSessionService()
    {
        IdleTimeout = DefaultIdleTimeout;
        _idleTimer = new System.Threading.Timer(
            static state => ((OperatorSessionService)state!).OnIdleTick(),
            this,
            TimeSpan.FromSeconds(30),
            TimeSpan.FromSeconds(30));
    }

    public AppAccessMode Mode
    {
        get
        {
            lock (_gate)
            {
                return _mode;
            }
        }
    }

    public bool IsOperator => Mode == AppAccessMode.Operator;

    public TimeSpan IdleTimeout { get; }

    public event EventHandler? ModeChanged;

    public Task<bool> TryUnlockAsync(CancellationToken cancellationToken = default)
    {
        // CredUI must run on the UI STA that owns OwnerHwnd — Task.Run (MTA) causes RPC_E_WRONG_THREAD.
        cancellationToken.ThrowIfCancellationRequested();
        if (!WindowsCredentialPrompt.TryAuthenticateAdministrator(OwnerHwnd, out var error, out var code))
        {
            if (!string.IsNullOrWhiteSpace(error))
            {
                throw new HostOperationException(error, code);
            }

            return Task.FromResult(false);
        }

        SetMode(AppAccessMode.Operator);
        NoteActivity();
        return Task.FromResult(true);
    }

    public bool CanUnlockBecauseProcessIsElevated
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    public void UnlockElevatedSession()
    {
        if (!CanUnlockBecauseProcessIsElevated)
        {
            throw new HostOperationException(L.Get("security.operator.notelevated"));
        }

        SetMode(AppAccessMode.Operator);
        NoteActivity();
    }

    public void Lock() => SetMode(AppAccessMode.Viewer);

    public void NoteActivity()
    {
        lock (_gate)
        {
            if (_mode != AppAccessMode.Operator)
            {
                return;
            }

            _lastActivityUtc = DateTime.UtcNow;
        }
    }

    public void EnsureOperator()
    {
        if (!IsOperator)
        {
            throw new HostOperationException(L.Get("security.operator.viewer"));
        }

        NoteActivity();
    }

    public void Dispose() => _idleTimer.Dispose();

    private void OnIdleTick()
    {
        lock (_gate)
        {
            if (_mode != AppAccessMode.Operator)
            {
                return;
            }

            if (DateTime.UtcNow - _lastActivityUtc < IdleTimeout)
            {
                return;
            }
        }

        SetMode(AppAccessMode.Viewer);
    }

    private void SetMode(AppAccessMode mode)
    {
        lock (_gate)
        {
            if (_mode == mode)
            {
                return;
            }

            _mode = mode;
            if (mode == AppAccessMode.Operator)
            {
                _lastActivityUtc = DateTime.UtcNow;
            }
        }

        ModeChanged?.Invoke(this, EventArgs.Empty);
    }
}

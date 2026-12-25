using BetterRDP.Core;
using BetterRDP.Core.Models;
using BetterRDP.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterRDP.HostApp.ViewModels;

public enum EnginePrimaryAction
{
    None,
    Install,
    Enable,
    Disable
}

public partial class EngineViewModel : ObservableObject
{
    private readonly ISessionHostEngine _engine;
    private readonly IAppLog _log;
    private readonly IOperatorSession _operator;

    public EngineViewModel(ISessionHostEngine engine, IAppLog log, IOperatorSession operatorSession)
    {
        _engine = engine;
        _log = log;
        _operator = operatorSession;
        _operator.ModeChanged += (_, _) => NotifyCommandState();
        L.Current.LanguageChanged += (_, _) => _ = RefreshAsync();
    }

    [ObservableProperty]
    private string statusTitle = L.Get("engine.cap.reading");

    [ObservableProperty]
    private string? attentionMessage;

    [ObservableProperty]
    private string? primaryActionHint;

    [ObservableProperty]
    private string primaryActionLabel = L.Get("engine.action.install");

    [ObservableProperty]
    private string? operationProgress;

    [ObservableProperty]
    private string termsrvVersion = "—";

    [ObservableProperty]
    private string engineVersion = "—";

    [ObservableProperty]
    private string payloadVersion = "—";

    [ObservableProperty]
    private bool updateAvailable;

    [ObservableProperty]
    private string? updateSummary;

    [ObservableProperty]
    private string health = "—";

    private bool _payloadReady;

    [ObservableProperty]
    private string healthDetail = "—";

    [ObservableProperty]
    private string sessionLimit = "—";

    [ObservableProperty]
    private string windowsState = "—";

    [ObservableProperty]
    private string collision = "—";

    [ObservableProperty]
    private string integrity = "—";

    [ObservableProperty]
    private string? errorMessage;

    [ObservableProperty]
    private string? notice;

    [ObservableProperty]
    private bool isBusy;

    [ObservableProperty]
    private bool hasLoadedStatus;

    private EngineCapability _capabilityKind = EngineCapability.Unknown;
    private EnginePrimaryAction _primaryAction = EnginePrimaryAction.None;
    private bool _hasBlockingCollision;
    private bool _hasCollisionWarning;
    private bool _healableConflict;

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    public bool HasNotice => !string.IsNullOrEmpty(Notice);

    public bool HasUpdateSummary => !string.IsNullOrEmpty(UpdateSummary);

    public bool HasAttention => !string.IsNullOrEmpty(AttentionMessage);

    public bool HasPrimaryActionHint => !string.IsNullOrEmpty(PrimaryActionHint);

    public bool HasOperationProgress => !string.IsNullOrEmpty(OperationProgress);

    public bool ShowPrimaryAction => _primaryAction != EnginePrimaryAction.None;

    public bool CanPrimaryAction => _primaryAction switch
    {
        EnginePrimaryAction.Install => CanInstall,
        EnginePrimaryAction.Enable => CanEnable,
        EnginePrimaryAction.Disable => CanDisable,
        _ => false
    };

    public EnginePrimaryAction PrimaryAction => _primaryAction;

    public bool IsReady { get; private set; }

    public bool CanRefresh => !IsBusy;

    public bool CanInstall => _operator.IsOperator
        && !IsBusy
        && (_capabilityKind is EngineCapability.NotInstalled or EngineCapability.Unknown
            || (_capabilityKind == EngineCapability.Conflicted && _healableConflict));

    public bool CanUninstall => _operator.IsOperator
        && !IsBusy
        && _capabilityKind is EngineCapability.Ready
            or EngineCapability.Unsupported
            or EngineCapability.Disabled
            or EngineCapability.NotInstalled;

    public bool CanEnable => _operator.IsOperator
        && !IsBusy
        && _capabilityKind == EngineCapability.Disabled;

    public bool CanDisable => _operator.IsOperator
        && !IsBusy
        && _capabilityKind is EngineCapability.Ready or EngineCapability.Unsupported;

    public bool CanUpdate => _operator.IsOperator
        && !IsBusy
        && _payloadReady
        && _capabilityKind is EngineCapability.Ready
            or EngineCapability.Disabled
            or EngineCapability.Unsupported;

    public bool ShowUpdateAction => CanUpdate && UpdateAvailable;

    public bool ShowMoreActions => CanUninstall || ShowUpdateAction;

    public bool NeedsOperator => !_operator.IsOperator;

    partial void OnErrorMessageChanged(string? value) => OnPropertyChanged(nameof(HasError));

    partial void OnNoticeChanged(string? value) => OnPropertyChanged(nameof(HasNotice));

    partial void OnUpdateSummaryChanged(string? value) => OnPropertyChanged(nameof(HasUpdateSummary));

    partial void OnAttentionMessageChanged(string? value) => OnPropertyChanged(nameof(HasAttention));

    partial void OnPrimaryActionHintChanged(string? value) => OnPropertyChanged(nameof(HasPrimaryActionHint));

    partial void OnOperationProgressChanged(string? value) => OnPropertyChanged(nameof(HasOperationProgress));

    partial void OnIsBusyChanged(bool value) => NotifyCommandState();

    [RelayCommand(CanExecute = nameof(AllowRefresh))]
    public async Task RefreshAsync() => await RunBusy(null, async () =>
    {
        Apply(await _engine.GetStatusAsync(CancellationToken.None));
        ErrorMessage = null;
    });

    [RelayCommand(CanExecute = nameof(AllowInstall))]
    public async Task<bool> InstallAsync() => await RunBusy(L.Get("engine.progress.install"), async () =>
    {
        Notice = null;
        await _engine.InstallAsync(CancellationToken.None);
        Apply(await _engine.GetStatusAsync(CancellationToken.None));
        ErrorMessage = null;
        Notice = L.Get("engine.notice.installed");
    });

    [RelayCommand(CanExecute = nameof(AllowUninstall))]
    public async Task<bool> UninstallAsync() => await RunBusy(L.Get("engine.progress.uninstall"), async () =>
    {
        Notice = null;
        await _engine.UninstallAsync(CancellationToken.None);
        Apply(await _engine.GetStatusAsync(CancellationToken.None));
        ErrorMessage = null;
        Notice = L.Get("engine.notice.uninstalled");
    });

    [RelayCommand(CanExecute = nameof(AllowEnable))]
    public async Task<bool> EnableAsync() => await RunBusy(L.Get("engine.progress.enable"), async () =>
    {
        Notice = null;
        await _engine.EnableAsync(CancellationToken.None);
        Apply(await _engine.GetStatusAsync(CancellationToken.None));
        ErrorMessage = null;
        Notice = L.Get("engine.notice.enabled");
    });

    [RelayCommand(CanExecute = nameof(AllowDisable))]
    public async Task<bool> DisableAsync() => await RunBusy(L.Get("engine.progress.disable"), async () =>
    {
        Notice = null;
        await _engine.DisableAsync(CancellationToken.None);
        var status = await _engine.GetStatusAsync(CancellationToken.None);
        Apply(status);
        ErrorMessage = null;
        Notice = status.WindowsStateRestored
            ? L.Get("engine.notice.disabledrestored")
            : L.Get("engine.notice.disabledincomplete");
    });

    [RelayCommand(CanExecute = nameof(AllowUpdate))]
    public async Task<bool> UpdateAsync() => await RunBusy(L.Get("engine.progress.update"), async () =>
    {
        Notice = null;
        await _engine.UpdateAsync(CancellationToken.None);
        Apply(await _engine.GetStatusAsync(CancellationToken.None));
        ErrorMessage = null;
        Notice = L.Get("engine.notice.updated");
    });

    public bool IsPrimaryActionStillAvailable() => CanPrimaryAction;

    public bool IsUninstallStillAvailable() => CanUninstall;

    public bool IsUpdateStillAvailable() => CanUpdate && UpdateAvailable;

    private async Task<bool> RunBusy(string? progress, Func<Task> action)
    {
        if (IsBusy)
        {
            return false;
        }

        if (progress is not null)
        {
            _operator.EnsureOperator();
        }

        IsBusy = true;
        OperationProgress = progress;
        NotifyCommandState();
        try
        {
            await action();
            if (progress is not null)
            {
                _operator.NoteActivity();
            }

            return true;
        }
        catch (Exception exception)
        {
            _log.Error(nameof(EngineViewModel), exception.Message, exception);
            ErrorMessage = BuildErrorGuidance(exception);
            Notice = null;
            try
            {
                Apply(await _engine.GetStatusAsync(CancellationToken.None));
            }
            catch (Exception statusException)
            {
                _log.Warning(
                    nameof(EngineViewModel),
                    L.Format("common.log.refreshfailed", ("detail", statusException.Message)));
                if (!HasLoadedStatus)
                {
                    StatusTitle = L.Get("common.unknown");
                    AttentionMessage = L.Get("engine.attention.readfailed");
                }
            }

            return false;
        }
        finally
        {
            OperationProgress = null;
            IsBusy = false;
        }
    }

    private string BuildErrorGuidance(Exception exception)
    {
        var message = exception.Message;
        if (exception is HostOperationException host)
        {
            if (host.Code is HostErrorCodes.FileInUse or HostErrorCodes.EnginePayload)
            {
                return message.Trim();
            }

            if (host.Code == HostErrorCodes.EngineUninstall)
            {
                var retry = L.Get("engine.error.refresh");
                return string.IsNullOrWhiteSpace(message)
                    ? retry
                    : $"{message.Trim()} {retry}";
            }
        }

        var next = _primaryAction switch
        {
            EnginePrimaryAction.Install => L.Get("engine.error.install"),
            EnginePrimaryAction.Enable => L.Get("engine.error.enable"),
            EnginePrimaryAction.Disable => L.Get("engine.error.disable"),
            _ => L.Get("engine.error.refresh")
        };

        return string.IsNullOrWhiteSpace(message)
            ? next
            : $"{message.Trim()} {next}";
    }

    private bool AllowRefresh() => CanRefresh;

    private bool AllowInstall() => CanInstall;

    private bool AllowUninstall() => CanUninstall;

    private bool AllowEnable() => CanEnable;

    private bool AllowDisable() => CanDisable;

    private bool AllowUpdate() => CanUpdate;

    private void NotifyCommandState()
    {
        UpdatePrimaryActionPresentation();
        OnPropertyChanged(nameof(CanRefresh));
        OnPropertyChanged(nameof(CanInstall));
        OnPropertyChanged(nameof(CanUninstall));
        OnPropertyChanged(nameof(CanEnable));
        OnPropertyChanged(nameof(CanDisable));
        OnPropertyChanged(nameof(CanUpdate));
        OnPropertyChanged(nameof(ShowUpdateAction));
        OnPropertyChanged(nameof(HasUpdateSummary));
        OnPropertyChanged(nameof(CanPrimaryAction));
        OnPropertyChanged(nameof(ShowPrimaryAction));
        OnPropertyChanged(nameof(ShowMoreActions));
        OnPropertyChanged(nameof(NeedsOperator));
        RefreshCommand.NotifyCanExecuteChanged();
        InstallCommand.NotifyCanExecuteChanged();
        UninstallCommand.NotifyCanExecuteChanged();
        EnableCommand.NotifyCanExecuteChanged();
        DisableCommand.NotifyCanExecuteChanged();
        UpdateCommand.NotifyCanExecuteChanged();
    }

    private static bool IsHealableConflict(EngineCollisionReport? report)
        => report?.HasBlocking == true
           && report.Findings
               .Where(f => f.Severity == EngineCollisionSeverity.Blocking)
               .All(f => string.Equals(f.Code, "foreign-servicedll", StringComparison.Ordinal));

    private static bool HasForeignWrapperLeftovers(BetterRDP.Core.Models.EngineCollisionReport? report)
        => report?.Findings.Any(f =>
               string.Equals(f.Code, "leftover-rdpwrap", StringComparison.Ordinal)
               || string.Equals(f.Code, "foreign-servicedll", StringComparison.Ordinal)) == true;

    private void Apply(EngineStatus status)
    {
        _capabilityKind = status.Capability;
        var report = status.Collision;
        _hasBlockingCollision = report?.HasBlocking == true;
        _hasCollisionWarning = report?.HasWarningOnly == true;
        _healableConflict = IsHealableConflict(report);

        StatusTitle = status.Capability switch
        {
            EngineCapability.Ready => L.Get("common.enabled"),
            EngineCapability.Unsupported => L.Get("common.enabled"),
            EngineCapability.Disabled => L.Get("common.disabled"),
            EngineCapability.NotInstalled => L.Get("engine.cap.notinstalled"),
            EngineCapability.Conflicted => L.Get("engine.cap.conflict"),
            EngineCapability.Unknown => HasLoadedStatus || IsBusy ? L.Get("common.unknown") : L.Get("engine.cap.reading"),
            _ => L.Get("common.unknown")
        };

        AttentionMessage = BuildAttentionMessage(status);
        TermsrvVersion = string.IsNullOrWhiteSpace(status.TermsrvVersion) ? "—" : status.TermsrvVersion;
        EngineVersion = string.IsNullOrWhiteSpace(status.EngineVersion) ? "—" : status.EngineVersion;
        PayloadVersion = string.IsNullOrWhiteSpace(status.PayloadVersion) ? "—" : status.PayloadVersion;
        UpdateAvailable = status.UpdateAvailable;
        UpdateSummary = status.UpdateState switch
        {
            EngineUpdateState.UpdateAvailable => L.Format(
                "engine.attention.update",
                ("installed", string.IsNullOrWhiteSpace(status.EngineVersion) ? "—" : status.EngineVersion),
                ("payload", string.IsNullOrWhiteSpace(status.PayloadVersion) ? "—" : status.PayloadVersion)),
            EngineUpdateState.UpToDate => L.Format(
                "engine.update.current",
                ("version", string.IsNullOrWhiteSpace(status.EngineVersion) ? "—" : status.EngineVersion)),
            _ => null
        };
        _payloadReady = !string.IsNullOrWhiteSpace(status.PayloadVersion)
            || !string.IsNullOrWhiteSpace(status.EngineVersion)
            || status.UpdateAvailable;
        Health = status.Health switch
        {
            EngineHealth.Healthy => L.Get("engine.healthlabel.healthy"),
            EngineHealth.Degraded => L.Get("engine.healthlabel.degraded"),
            EngineHealth.Unhealthy => L.Get("engine.healthlabel.unhealthy"),
            _ => L.Get("common.unknown")
        };
        HealthDetail = string.IsNullOrWhiteSpace(status.HealthDetail) ? "—" : status.HealthDetail;
        SessionLimit = status.SessionLimitLifted
            ? L.Get("engine.limit.lifted")
            : L.Get("engine.limit.windows");
        WindowsState = status.WindowsStateRestored
            ? L.Get("engine.windows.restored")
            : status.SessionLimitLifted
                ? L.Get("engine.windows.active")
                : status.Capability == EngineCapability.Conflicted
                    ? L.Get("engine.windows.conflict")
                    : status.Capability == EngineCapability.Unsupported
                        ? L.Get("engine.windows.inactive")
                        : status.Capability == EngineCapability.NotInstalled
                            ? L.Get("engine.windows.incomplete")
                            : L.Get("engine.windows.foreign");
        Collision = report is null || !report.HasAny
            ? L.Get("engine.collision.none")
            : report.HasBlocking
                ? L.Format("engine.collision.blocking", ("summary", report.Summary))
                : L.Format("engine.collision.warning", ("summary", report.Summary));
        Integrity = string.IsNullOrWhiteSpace(status.Integrity) ? "—" : status.Integrity;
        IsReady = status.Capability == EngineCapability.Ready;
        HasLoadedStatus = true;
        OnPropertyChanged(nameof(IsReady));
        NotifyCommandState();
    }

    private string? BuildAttentionMessage(EngineStatus status)
    {
        if (status.Capability == EngineCapability.Conflicted)
        {
            return IsHealableConflict(status.Collision)
                ? L.Get("engine.attention.heal")
                : L.Get("engine.attention.repair");
        }

        if (status.Capability == EngineCapability.Unsupported)
        {
            if (status.ReasonCode == "patch-not-in-memory")
            {
                return L.Get("engine.attention.memory");
            }

            if (status.ReasonCode == "missing-ini-section")
            {
                return L.Get("engine.attention.section");
            }

            return Shorten(status.Message, L.Get("engine.attention.limit"));
        }

        if (status.Capability is EngineCapability.Disabled or EngineCapability.NotInstalled
            && HasForeignWrapperLeftovers(status.Collision))
        {
            return status.Capability == EngineCapability.NotInstalled
                ? L.Get("engine.attention.leftoverinstall")
                : L.Get("engine.attention.leftover");
        }

        // Soft Authenticode/catalog warnings on stock termsrv are not "foreign wrapper" leftovers.

        if (status.Capability is EngineCapability.Ready or EngineCapability.Disabled
            && status.Health == EngineHealth.Unhealthy)
        {
            return Shorten(status.Message, L.Get("engine.attention.unhealthy"));
        }

        if (status.Capability == EngineCapability.Ready && status.Health == EngineHealth.Degraded)
        {
            return Shorten(status.Message, L.Get("engine.attention.degraded"));
        }

        return null;    }

    private void UpdatePrimaryActionPresentation()
    {
        _primaryAction = !HasLoadedStatus
            ? EnginePrimaryAction.None
            : _capabilityKind switch
            {
                EngineCapability.NotInstalled => EnginePrimaryAction.Install,
                EngineCapability.Unknown => EnginePrimaryAction.Install,
                EngineCapability.Conflicted => EnginePrimaryAction.Install,
                EngineCapability.Disabled => EnginePrimaryAction.Enable,
                EngineCapability.Ready => EnginePrimaryAction.Disable,
                EngineCapability.Unsupported => EnginePrimaryAction.Disable,
                _ => EnginePrimaryAction.None
            };

        PrimaryActionLabel = _primaryAction switch
        {
            EnginePrimaryAction.Install => L.Get("engine.action.install"),
            EnginePrimaryAction.Enable => L.Get("common.enable"),
            EnginePrimaryAction.Disable => L.Get("common.disable"),
            _ => L.Get("engine.action.install")
        };

        PrimaryActionHint = BuildPrimaryActionHint();
        OnPropertyChanged(nameof(PrimaryAction));
    }

    private string? BuildPrimaryActionHint()
    {
        if (_primaryAction == EnginePrimaryAction.None || CanPrimaryAction || IsBusy)
        {
            return null;
        }

        if (_primaryAction == EnginePrimaryAction.Install && _capabilityKind == EngineCapability.Conflicted && !_healableConflict)
        {
            return L.Get("engine.hint.repair");
        }

        if (_primaryAction == EnginePrimaryAction.Install && _hasBlockingCollision)
        {
            return L.Get("engine.hint.installcollision");
        }

        if (_primaryAction == EnginePrimaryAction.Enable && _hasBlockingCollision)
        {
            return L.Get("engine.hint.enablecollision");
        }

        if (!HasLoadedStatus)
        {
            return L.Get("engine.hint.reading");
        }

        return null;
    }

    private static string Shorten(string? message, string fallback)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return fallback;
        }

        var text = message.Trim();
        if (text.Length <= 140)
        {
            return text;
        }

        return fallback;
    }
}

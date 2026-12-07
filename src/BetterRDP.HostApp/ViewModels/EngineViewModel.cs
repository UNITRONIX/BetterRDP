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
    }

    [ObservableProperty]
    private string statusTitle = "Odczytywanie…";

    [ObservableProperty]
    private string? attentionMessage;

    [ObservableProperty]
    private string? primaryActionHint;

    [ObservableProperty]
    private string primaryActionLabel = "Zainstaluj";

    [ObservableProperty]
    private string? operationProgress;

    [ObservableProperty]
    private string termsrvVersion = "—";

    [ObservableProperty]
    private string health = "—";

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

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    public bool HasNotice => !string.IsNullOrEmpty(Notice);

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
        && _capabilityKind is EngineCapability.NotInstalled or EngineCapability.Unknown;

    public bool CanUninstall => _operator.IsOperator
        && !IsBusy
        && _capabilityKind is EngineCapability.Ready or EngineCapability.Unsupported or EngineCapability.Disabled;

    public bool CanEnable => _operator.IsOperator
        && !IsBusy
        && _capabilityKind == EngineCapability.Disabled;

    public bool CanDisable => _operator.IsOperator
        && !IsBusy
        && _capabilityKind is EngineCapability.Ready or EngineCapability.Unsupported;

    public bool ShowMoreActions => CanUninstall;

    public bool NeedsOperator => !_operator.IsOperator;

    partial void OnErrorMessageChanged(string? value) => OnPropertyChanged(nameof(HasError));

    partial void OnNoticeChanged(string? value) => OnPropertyChanged(nameof(HasNotice));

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
    public async Task<bool> InstallAsync() => await RunBusy("Instalowanie silnika…", async () =>
    {
        Notice = null;
        await _engine.InstallAsync(CancellationToken.None);
        Apply(await _engine.GetStatusAsync(CancellationToken.None));
        ErrorMessage = null;
        Notice = "Silnik zainstalowany i włączony.";
    });

    [RelayCommand(CanExecute = nameof(AllowUninstall))]
    public async Task<bool> UninstallAsync() => await RunBusy("Odinstalowywanie silnika…", async () =>
    {
        Notice = null;
        await _engine.UninstallAsync(CancellationToken.None);
        Apply(await _engine.GetStatusAsync(CancellationToken.None));
        ErrorMessage = null;
        Notice = "Silnik odinstalowany.";
    });

    [RelayCommand(CanExecute = nameof(AllowEnable))]
    public async Task<bool> EnableAsync() => await RunBusy("Włączanie silnika…", async () =>
    {
        Notice = null;
        await _engine.EnableAsync(CancellationToken.None);
        Apply(await _engine.GetStatusAsync(CancellationToken.None));
        ErrorMessage = null;
        Notice = "Silnik włączony.";
    });

    [RelayCommand(CanExecute = nameof(AllowDisable))]
    public async Task<bool> DisableAsync() => await RunBusy("Wyłączanie silnika…", async () =>
    {
        Notice = null;
        await _engine.DisableAsync(CancellationToken.None);
        var status = await _engine.GetStatusAsync(CancellationToken.None);
        Apply(status);
        ErrorMessage = null;
        Notice = status.WindowsStateRestored
            ? "Silnik wyłączony. Stan Windows przywrócony."
            : "Silnik wyłączony. Sprawdź szczegóły techniczne — przywracanie może być niekompletne.";
    });

    public bool IsPrimaryActionStillAvailable() => CanPrimaryAction;

    public bool IsUninstallStillAvailable() => CanUninstall;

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
            ErrorMessage = BuildErrorGuidance(exception.Message);
            Notice = null;
            try
            {
                Apply(await _engine.GetStatusAsync(CancellationToken.None));
            }
            catch (Exception statusException)
            {
                _log.Warning(nameof(EngineViewModel), $"Nie udało się odświeżyć statusu po błędzie: {statusException.Message}");
                if (!HasLoadedStatus)
                {
                    StatusTitle = "Nieznany";
                    AttentionMessage = "Nie udało się odczytać stanu silnika.";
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

    private string BuildErrorGuidance(string message)
    {
        if (!string.IsNullOrWhiteSpace(message)
            && (message.Contains("being used by another process", StringComparison.OrdinalIgnoreCase)
                || message.Contains("nadal używany", StringComparison.OrdinalIgnoreCase)))
        {
            return message.Trim();
        }

        var next = _primaryAction switch
        {
            EnginePrimaryAction.Install => "Usuń konflikt albo odśwież stan i spróbuj ponownie.",
            EnginePrimaryAction.Enable => "Sprawdź szczegóły techniczne, potem spróbuj ponownie.",
            EnginePrimaryAction.Disable => "Odśwież stan. Jeśli usługa nie działa, sprawdź TermService w szczegółach.",
            _ => "Odśwież stan i sprawdź szczegóły techniczne."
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

    private void NotifyCommandState()
    {
        UpdatePrimaryActionPresentation();
        OnPropertyChanged(nameof(CanRefresh));
        OnPropertyChanged(nameof(CanInstall));
        OnPropertyChanged(nameof(CanUninstall));
        OnPropertyChanged(nameof(CanEnable));
        OnPropertyChanged(nameof(CanDisable));
        OnPropertyChanged(nameof(CanPrimaryAction));
        OnPropertyChanged(nameof(ShowPrimaryAction));
        OnPropertyChanged(nameof(ShowMoreActions));
        OnPropertyChanged(nameof(NeedsOperator));
        RefreshCommand.NotifyCanExecuteChanged();
        InstallCommand.NotifyCanExecuteChanged();
        UninstallCommand.NotifyCanExecuteChanged();
        EnableCommand.NotifyCanExecuteChanged();
        DisableCommand.NotifyCanExecuteChanged();
    }

    private void Apply(EngineStatus status)
    {
        _capabilityKind = status.Capability;
        var report = status.Collision;
        _hasBlockingCollision = report?.HasBlocking == true;
        _hasCollisionWarning = report?.HasWarningOnly == true;

        StatusTitle = status.Capability switch
        {
            EngineCapability.Ready => "Włączony",
            EngineCapability.Unsupported => "Włączony",
            EngineCapability.Disabled => "Wyłączony",
            EngineCapability.NotInstalled => "Niezainstalowany",
            EngineCapability.Conflicted => "Kolizja",
            EngineCapability.Unknown => HasLoadedStatus || IsBusy ? "Nieznany" : "Odczytywanie…",
            _ => "Nieznany"
        };

        AttentionMessage = BuildAttentionMessage(status);
        TermsrvVersion = string.IsNullOrWhiteSpace(status.TermsrvVersion) ? "—" : status.TermsrvVersion;
        Health = status.Health switch
        {
            EngineHealth.Healthy => "Zdrowy",
            EngineHealth.Degraded => "Ostrzeżenie",
            EngineHealth.Unhealthy => "Niesprawny",
            _ => "Nieznany"
        };
        HealthDetail = string.IsNullOrWhiteSpace(status.HealthDetail) ? "—" : status.HealthDetail;
        SessionLimit = status.SessionLimitLifted
            ? "Wyłączony (wiele sesji)"
            : "Włączony (1 sesja Windows)";
        WindowsState = status.WindowsStateRestored
            ? "Przywrócony (stock Windows)"
            : status.SessionLimitLifted
                ? "Zmodyfikowany (silnik aktywny)"
                : status.Capability == EngineCapability.Conflicted
                    ? "Konflikt (obcy wrapper / patch)"
                    : "Niepewny / obcy";
        Collision = report is null || !report.HasAny
            ? "Brak"
            : report.HasBlocking
                ? "Blokująca — " + report.Summary
                : "Ostrzeżenie — " + report.Summary;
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
            return "Inny wrapper lub patch blokuje BetterRDP. Usuń konflikt, zanim zainstalujesz albo włączysz silnik.";
        }

        if (status.Capability == EngineCapability.Unsupported)
        {
            return "Ten build Windows nie jest w katalogu silnika. Możesz wyłączyć silnik przed aktualizacją.";
        }

        if (status.Capability == EngineCapability.Disabled && _hasCollisionWarning)
        {
            return "Wykryto pozostałości innego wrappera. Rozważ ich usunięcie.";
        }

        if (status.Capability == EngineCapability.NotInstalled && _hasCollisionWarning)
        {
            return "Wykryto pozostałości innego wrappera. Usuń je przed instalacją.";
        }

        if (status.Capability is EngineCapability.Ready or EngineCapability.Disabled
            && status.Health == EngineHealth.Unhealthy)
        {
            return Shorten(status.Message, "Silnik wymaga uwagi. Sprawdź szczegóły techniczne.");
        }

        if (status.Capability == EngineCapability.Ready && status.Health == EngineHealth.Degraded)
        {
            return Shorten(status.Message, "Silnik działa z ostrzeżeniem. Szczegóły są poniżej.");
        }

        return null;
    }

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
            EnginePrimaryAction.Install => "Zainstaluj",
            EnginePrimaryAction.Enable => "Włącz",
            EnginePrimaryAction.Disable => "Wyłącz",
            _ => "Zainstaluj"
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

        if (_primaryAction == EnginePrimaryAction.Install && _capabilityKind == EngineCapability.Conflicted)
        {
            return "Zablokowane: najpierw usuń konflikt z innym wrapperem.";
        }

        if (_primaryAction == EnginePrimaryAction.Install && _hasBlockingCollision)
        {
            return "Zablokowane: wykryto kolizję blokującą instalację.";
        }

        if (_primaryAction == EnginePrimaryAction.Enable && _hasBlockingCollision)
        {
            return "Zablokowane: wykryto kolizję blokującą włączenie.";
        }

        if (!HasLoadedStatus)
        {
            return "Zablokowane: trwa odczyt stanu.";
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

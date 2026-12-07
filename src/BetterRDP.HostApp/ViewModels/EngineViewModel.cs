using BetterRDP.Core.Models;
using BetterRDP.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterRDP.HostApp.ViewModels;

public partial class EngineViewModel : ObservableObject
{
    private readonly ISessionHostEngine _engine;

    public EngineViewModel(ISessionHostEngine engine) => _engine = engine;

    [ObservableProperty]
    private string capability = "…";

    [ObservableProperty]
    private string message = "Sprawdzanie silnika…";

    [ObservableProperty]
    private string termsrvVersion = "—";

    [ObservableProperty]
    private string health = "—";

    [ObservableProperty]
    private string healthDetail = "—";

    [ObservableProperty]
    private string sessionLimit = "—";

    [ObservableProperty]
    private string? errorMessage;

    [ObservableProperty]
    private string? notice;

    [ObservableProperty]
    private bool isBusy;

    private EngineCapability _capabilityKind = EngineCapability.Unknown;

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    public bool HasNotice => !string.IsNullOrEmpty(Notice);

    public bool IsReady { get; private set; }

    public bool CanRefresh => !IsBusy;

    public bool CanInstall => !IsBusy
        && _capabilityKind is EngineCapability.NotInstalled or EngineCapability.Unknown;

    public bool CanUninstall => !IsBusy
        && _capabilityKind is EngineCapability.Ready or EngineCapability.Unsupported or EngineCapability.Disabled;

    public bool CanEnable => !IsBusy && _capabilityKind == EngineCapability.Disabled;

    public bool CanDisable => !IsBusy
        && _capabilityKind is EngineCapability.Ready or EngineCapability.Unsupported;

    partial void OnErrorMessageChanged(string? value) => OnPropertyChanged(nameof(HasError));

    partial void OnNoticeChanged(string? value) => OnPropertyChanged(nameof(HasNotice));

    partial void OnIsBusyChanged(bool value)
    {
        NotifyCommandState();
    }

    [RelayCommand(CanExecute = nameof(AllowRefresh))]
    public async Task RefreshAsync() => await RunBusy(async () =>
    {
        Apply(await _engine.GetStatusAsync(CancellationToken.None));
        ErrorMessage = null;
    });

    [RelayCommand(CanExecute = nameof(AllowInstall))]
    public async Task InstallAsync() => await RunBusy(async () =>
    {
        Notice = null;
        await _engine.InstallAsync(CancellationToken.None);
        Apply(await _engine.GetStatusAsync(CancellationToken.None));
        ErrorMessage = null;
        Notice = "Silnik zainstalowany i włączony. Limit jednej sesji jest wyłączony (TermService zrestartowany).";
    });

    [RelayCommand(CanExecute = nameof(AllowUninstall))]
    public async Task UninstallAsync() => await RunBusy(async () =>
    {
        Notice = null;
        await _engine.UninstallAsync(CancellationToken.None);
        Apply(await _engine.GetStatusAsync(CancellationToken.None));
        ErrorMessage = null;
        Notice = "Silnik odinstalowany. Limit sesji Windows wrócił, pliki usunięte.";
    });

    [RelayCommand(CanExecute = nameof(AllowEnable))]
    public async Task EnableAsync() => await RunBusy(async () =>
    {
        Notice = null;
        await _engine.EnableAsync(CancellationToken.None);
        Apply(await _engine.GetStatusAsync(CancellationToken.None));
        ErrorMessage = null;
        Notice = "Silnik włączony — limit jednej sesji wyłączony.";
    });

    [RelayCommand(CanExecute = nameof(AllowDisable))]
    public async Task DisableAsync() => await RunBusy(async () =>
    {
        Notice = null;
        await _engine.DisableAsync(CancellationToken.None);
        Apply(await _engine.GetStatusAsync(CancellationToken.None));
        ErrorMessage = null;
        Notice = "Silnik wyłączony — stock termsrv.dll. Bezpieczne przed Windows Update; pliki silnika zachowane.";
    });

    private async Task RunBusy(Func<Task> action)
    {
        IsBusy = true;
        try
        {
            await action();
        }
        catch (Exception exception)
        {
            ErrorMessage = exception.Message;
            try
            {
                Apply(await _engine.GetStatusAsync(CancellationToken.None));
            }
            catch
            {
                // keep previous UI state
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool AllowRefresh() => CanRefresh;

    private bool AllowInstall() => CanInstall;

    private bool AllowUninstall() => CanUninstall;

    private bool AllowEnable() => CanEnable;

    private bool AllowDisable() => CanDisable;

    private void NotifyCommandState()
    {
        OnPropertyChanged(nameof(CanRefresh));
        OnPropertyChanged(nameof(CanInstall));
        OnPropertyChanged(nameof(CanUninstall));
        OnPropertyChanged(nameof(CanEnable));
        OnPropertyChanged(nameof(CanDisable));
        RefreshCommand.NotifyCanExecuteChanged();
        InstallCommand.NotifyCanExecuteChanged();
        UninstallCommand.NotifyCanExecuteChanged();
        EnableCommand.NotifyCanExecuteChanged();
        DisableCommand.NotifyCanExecuteChanged();
    }

    private void Apply(EngineStatus status)
    {
        _capabilityKind = status.Capability;
        Capability = status.Capability switch
        {
            EngineCapability.Ready => "Gotowy (włączony)",
            EngineCapability.Disabled => "Wyłączony (bezpieczny WU)",
            EngineCapability.NotInstalled => "Nie zainstalowany",
            EngineCapability.Unsupported => "Build nieobsługiwany",
            _ => "Nieznany"
        };
        Message = status.Message;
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
        IsReady = status.Capability == EngineCapability.Ready;
        OnPropertyChanged(nameof(IsReady));
        NotifyCommandState();
    }
}

using System.Collections.ObjectModel;
using BetterRDP.Core.Models;
using BetterRDP.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterRDP.HostApp.ViewModels;

public partial class ConnectionViewModel : ObservableObject
{
    private readonly IHostRdpStatus _status;
    private readonly IRdpHostControl _control;
    private readonly IConnectionProfileExporter _exporter;
    private readonly IAppLog _log;
    private readonly IOperatorSession _operator;

    private bool _remoteDesktopEnabled;
    private bool _termServiceRunning;
    private bool? _firewallAllowsPort;
    private bool _suppressNlaToggle;
    private bool _hasDiagnostic;

    public ConnectionViewModel(
        IHostRdpStatus status,
        IRdpHostControl control,
        IConnectionProfileExporter exporter,
        IAppLog log,
        IOperatorSession operatorSession)
    {
        _status = status;
        _control = control;
        _exporter = exporter;
        _log = log;
        _operator = operatorSession;
        _operator.ModeChanged += (_, _) => NotifyCommandState();
        L.Current.LanguageChanged += (_, _) =>
        {
            if (!_hasDiagnostic)
            {
                DiagnosticSummary = L.Get("connection.diagnostic.hint");
            }

            _ = RefreshAsync();
        };
    }

    public ObservableCollection<string> Addresses { get; } = [];

    [ObservableProperty]
    private string? selectedAddress;

    [ObservableProperty]
    private string remoteDesktopState = "…";

    [ObservableProperty]
    private string serviceState = "…";

    [ObservableProperty]
    private string nlaState = "…";

    [ObservableProperty]
    private string firewallState = "…";

    [ObservableProperty]
    private string listeningState = "…";

    [ObservableProperty]
    private string portText = "…";

    [ObservableProperty]
    private int port = 3389;

    [ObservableProperty]
    private bool nlaRequired = true;

    [ObservableProperty]
    private string diagnosticSummary = L.Get("connection.diagnostic.hint");

    [ObservableProperty]
    private string? errorMessage;

    [ObservableProperty]
    private string? notice;

    [ObservableProperty]
    private bool isBusy;

    [ObservableProperty]
    private string? operationProgress;

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    public bool HasNotice => !string.IsNullOrEmpty(Notice);

    public bool HasOperationProgress => !string.IsNullOrEmpty(OperationProgress);

    public bool CanRefresh => !IsBusy;

    public bool CanEnableRemoteDesktop => _operator.IsOperator && !IsBusy && !_remoteDesktopEnabled;

    public bool CanDisableRemoteDesktop => _operator.IsOperator && !IsBusy && _remoteDesktopEnabled;

    public bool CanStartTermService => _operator.IsOperator && !IsBusy && !_termServiceRunning;

    public bool CanToggleNla => _operator.IsOperator && !IsBusy;

    /// <summary>Available when the configured TCP port lacks an active allow rule (or state is unknown).</summary>
    public bool CanOpenFirewall => _operator.IsOperator && !IsBusy && _firewallAllowsPort != true;

    public bool CanDiagnose => !IsBusy;

    public bool NeedsOperator => !_operator.IsOperator;

    partial void OnErrorMessageChanged(string? value) => OnPropertyChanged(nameof(HasError));

    partial void OnNoticeChanged(string? value) => OnPropertyChanged(nameof(HasNotice));

    partial void OnIsBusyChanged(bool value) => NotifyCommandState();

    partial void OnOperationProgressChanged(string? value)
        => OnPropertyChanged(nameof(HasOperationProgress));

    partial void OnNlaRequiredChanged(bool value)
    {
        if (_suppressNlaToggle || IsBusy)
        {
            return;
        }

        _ = ApplyNlaAsync(value);
    }

    [RelayCommand(CanExecute = nameof(AllowRefresh))]
    public async Task RefreshAsync() => await RunBusy(L.Get("connection.progress.refresh"), async () =>
    {
        await LoadStatusAsync();
        ErrorMessage = null;
    }, requiresOperator: false);

    [RelayCommand(CanExecute = nameof(AllowEnableRemoteDesktop))]
    public async Task EnableRemoteDesktopAsync() => await RunBusy(L.Get("connection.progress.enable"), async () =>
    {
        Notice = null;
        await _control.EnableRemoteDesktopAsync(CancellationToken.None);
        await LoadStatusAsync();
        ErrorMessage = null;
        Notice = L.Get("connection.notice.enabled");
    });

    [RelayCommand(CanExecute = nameof(AllowDisableRemoteDesktop))]
    public async Task DisableRemoteDesktopAsync() => await RunBusy(L.Get("connection.progress.disable"), async () =>
    {
        Notice = null;
        await _control.DisableRemoteDesktopAsync(CancellationToken.None);
        await LoadStatusAsync();
        ErrorMessage = null;
        Notice = L.Get("connection.notice.disabled");
    });

    [RelayCommand(CanExecute = nameof(AllowStartTermService))]
    public async Task StartTermServiceAsync() => await RunBusy(L.Get("connection.progress.service"), async () =>
    {
        Notice = null;
        await _control.StartTermServiceAsync(CancellationToken.None);
        await LoadStatusAsync();
        ErrorMessage = null;
        Notice = L.Get("connection.notice.service");
    });

    [RelayCommand(CanExecute = nameof(AllowOpenFirewall))]
    public async Task OpenFirewallAsync() => await RunBusy(L.Get("connection.progress.firewall"), async () =>
    {
        Notice = null;
        await _control.EnsureFirewallAllowsPortAsync(CancellationToken.None);
        await LoadStatusAsync();
        ErrorMessage = null;
        Notice = L.Format("connection.notice.firewall", ("port", Port));
    });

    [RelayCommand(CanExecute = nameof(AllowDiagnose))]
    public async Task DiagnoseAsync() => await RunBusy(L.Get("connection.progress.diagnose"), async () =>
    {
        Notice = null;
        var diagnostic = await _control.DiagnoseAsync(CancellationToken.None);
        ApplyDiagnostic(diagnostic);
        await LoadStatusAsync();
        ErrorMessage = null;
        Notice = L.Get("connection.notice.diagnosed");
    }, requiresOperator: false);

    public string BuildRdpFile() => _exporter.BuildRdpFile(RequireProfile());

    public string BuildMstscCommand() => _exporter.BuildMstscCommand(RequireProfile());

    public void SetNotice(string message) => Notice = message;

    public void ReportUiError(string message, Exception? exception = null)
    {
        _log.Error(nameof(ConnectionViewModel), message, exception);
        ErrorMessage = message;
    }

    private async Task ApplyNlaAsync(bool required)
    {
        await RunBusy(L.Get("connection.progress.nla"), async () =>
        {
            Notice = null;
            await _control.SetNlaRequiredAsync(required, CancellationToken.None);
            await LoadStatusAsync();
            ErrorMessage = null;
            Notice = required ? L.Get("connection.notice.nlaon") : L.Get("connection.notice.nlaoff");
        });
    }

    private async Task LoadStatusAsync()
    {
        var status = await _status.GetStatusAsync(CancellationToken.None);
        ApplyStatus(status);
    }

    private void ApplyStatus(RdpHostStatus status)
    {
        _remoteDesktopEnabled = status.RemoteDesktopEnabled;
        _termServiceRunning = status.TermServiceRunning;
        _firewallAllowsPort = status.FirewallAllowsPort;
        RemoteDesktopState = status.RemoteDesktopEnabled ? L.Get("common.enabled") : L.Get("common.disabled");
        ServiceState = status.TermServiceRunning ? L.Get("connection.state.running") : L.Get("connection.state.stopped");
        NlaState = status.NlaRequired ? L.Get("connection.nla.required") : L.Get("common.off");
        FirewallState = status.FirewallAllowsPort switch
        {
            true => L.Get("connection.firewall.allow"),
            false => L.Get("connection.firewall.missing"),
            _ => L.Get("common.unknown")
        };
        ListeningState = status.Listening ? L.Get("connection.listen.on") : L.Get("connection.listen.off");
        Port = status.Port;
        PortText = status.Port.ToString();
        _suppressNlaToggle = true;
        try
        {
            NlaRequired = status.NlaRequired;
        }
        finally
        {
            _suppressNlaToggle = false;
        }

        ReplaceAddresses(status);
        NotifyCommandState();
    }

    private void ApplyDiagnostic(PortDiagnostic diagnostic)
    {
        _hasDiagnostic = true;
        DiagnosticSummary = diagnostic.Summary;
        Port = diagnostic.Port;
        PortText = diagnostic.Port.ToString();
    }

    private async Task RunBusy(string? progress, Func<Task> action, bool requiresOperator = true)
    {
        if (IsBusy)
        {
            return;
        }

        var mutating = progress is not null && requiresOperator;
        if (mutating)
        {
            _operator.EnsureOperator();
        }

        IsBusy = true;
        OperationProgress = progress;
        NotifyCommandState();
        try
        {
            await action();
            if (mutating)
            {
                _operator.NoteActivity();
            }
        }
        catch (Exception exception)
        {
            ReportError(exception);
            try
            {
                await LoadStatusAsync();
            }
            catch (Exception refreshException)
            {
                _log.Warning(
                    nameof(ConnectionViewModel),
                    L.Format("common.log.refreshfailed", ("detail", refreshException.Message)));
            }
        }
        finally
        {
            OperationProgress = null;
            IsBusy = false;
        }
    }

    private bool AllowRefresh() => CanRefresh;

    private bool AllowEnableRemoteDesktop() => CanEnableRemoteDesktop;

    private bool AllowDisableRemoteDesktop() => CanDisableRemoteDesktop;

    private bool AllowStartTermService() => CanStartTermService;

    private bool AllowOpenFirewall() => CanOpenFirewall;

    private bool AllowDiagnose() => CanDiagnose;

    private void NotifyCommandState()
    {
        OnPropertyChanged(nameof(CanRefresh));
        OnPropertyChanged(nameof(CanEnableRemoteDesktop));
        OnPropertyChanged(nameof(CanDisableRemoteDesktop));
        OnPropertyChanged(nameof(CanStartTermService));
        OnPropertyChanged(nameof(CanToggleNla));
        OnPropertyChanged(nameof(CanOpenFirewall));
        OnPropertyChanged(nameof(CanDiagnose));
        OnPropertyChanged(nameof(NeedsOperator));
        RefreshCommand.NotifyCanExecuteChanged();
        EnableRemoteDesktopCommand.NotifyCanExecuteChanged();
        DisableRemoteDesktopCommand.NotifyCanExecuteChanged();
        StartTermServiceCommand.NotifyCanExecuteChanged();
        OpenFirewallCommand.NotifyCanExecuteChanged();
        DiagnoseCommand.NotifyCanExecuteChanged();
    }

    private ConnectionProfile RequireProfile()
    {
        if (string.IsNullOrWhiteSpace(SelectedAddress))
        {
            throw new InvalidOperationException(L.Get("connection.address.required"));
        }

        return new ConnectionProfile(SelectedAddress, Port);
    }

    private void ReportError(Exception exception)
    {
        _log.Error(nameof(ConnectionViewModel), exception.Message, exception);
        ErrorMessage = exception.Message;
    }

    private void ReplaceAddresses(RdpHostStatus status)
    {
        var previous = SelectedAddress;
        Addresses.Clear();
        Addresses.Add(status.HostName);
        foreach (var address in status.IPv4Addresses)
        {
            if (!Addresses.Contains(address))
            {
                Addresses.Add(address);
            }
        }

        SelectedAddress = previous is not null && Addresses.Contains(previous)
            ? previous
            : status.HostName;
    }
}

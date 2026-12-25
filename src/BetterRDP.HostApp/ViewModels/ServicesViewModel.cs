using BetterRDP.Core;
using BetterRDP.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterRDP.HostApp.ViewModels;

public enum ServiceRowKind
{
    Core,
    Connector
}

public sealed partial class ServiceRowViewModel : ObservableObject
{
    public ServiceRowViewModel(string serviceName, ServiceRowKind kind)
    {
        ServiceName = serviceName;
        Kind = kind;
    }

    public string ServiceName { get; }

    public ServiceRowKind Kind { get; }

    [ObservableProperty]
    private string statusText = "—";

    [ObservableProperty]
    private int startModeIndex;

    [ObservableProperty]
    private bool isBusy;

    [ObservableProperty]
    private bool canEdit;

    [ObservableProperty]
    private bool canStart;

    [ObservableProperty]
    private bool canStop;

    [ObservableProperty]
    private bool canRestart;

    public void Apply(ServiceStatus status, bool operatorMode)
    {
        StatusText = L.Get(status.State switch
        {
            ServiceRunState.Running => "services.state.running",
            ServiceRunState.Stopped => "services.state.stopped",
            ServiceRunState.StartPending => "services.state.starting",
            ServiceRunState.StopPending => "services.state.stopping",
            ServiceRunState.Paused => "services.state.paused",
            ServiceRunState.NotInstalled => "services.state.notinstalled",
            _ => "services.state.unknown"
        });
        StartModeIndex = status.StartKind switch
        {
            ServiceStartKind.AutomaticDelayed => 1,
            ServiceStartKind.Manual => 2,
            ServiceStartKind.Disabled => 3,
            _ => 0
        };
        CanEdit = operatorMode && status.Installed && !IsBusy;
        CanStart = operatorMode && status.CanStart && !IsBusy;
        CanStop = operatorMode && status.CanStop && !IsBusy;
        CanRestart = operatorMode && status.Installed && !IsBusy;
    }

    public ServiceStartKind SelectedStartKind(int index) => index switch
    {
        1 => ServiceStartKind.AutomaticDelayed,
        2 => ServiceStartKind.Manual,
        3 => ServiceStartKind.Disabled,
        _ => ServiceStartKind.Automatic
    };

    public void SetBusy(bool busy)
    {
        IsBusy = busy;
        CanEdit = false;
        CanStart = false;
        CanStop = false;
        CanRestart = false;
    }

    public void SetOperatorMode(bool operatorMode)
    {
        if (!operatorMode)
        {
            CanEdit = false;
            CanStart = false;
            CanStop = false;
            CanRestart = false;
        }
    }
}

public partial class ServicesViewModel : ObservableObject
{
    private readonly IServiceManagement _services;
    private readonly IAppLog _log;
    private readonly IOperatorSession _operator;

    public ServicesViewModel(IServiceManagement services, IAppLog log, IOperatorSession operatorSession)
    {
        _services = services;
        _log = log;
        _operator = operatorSession;
        _operator.ModeChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(CanManage));
            OnPropertyChanged(nameof(NeedsOperator));
            _ = LoadAsync();
        };
    }

    public ServiceRowViewModel Core { get; } = new("BetterRDP", ServiceRowKind.Core);

    public ServiceRowViewModel Connector { get; } = new("BetterRDP.Connector", ServiceRowKind.Connector);

    public bool CanManage => _operator.IsOperator;

    public bool NeedsOperator => !CanManage;

    [ObservableProperty]
    private string? errorMessage;

    [ObservableProperty]
    private string? notice;

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    public bool HasNotice => !string.IsNullOrEmpty(Notice);

    partial void OnErrorMessageChanged(string? value) => OnPropertyChanged(nameof(HasError));

    partial void OnNoticeChanged(string? value) => OnPropertyChanged(nameof(HasNotice));

    public async Task LoadAsync()
    {
        try
        {
            var core = await Task.Run(() => _services.GetStatus(Core.ServiceName));
            var connector = await Task.Run(() => _services.GetStatus(Connector.ServiceName));
            Core.Apply(core, CanManage);
            Connector.Apply(connector, CanManage);
            ErrorMessage = null;
        }
        catch (Exception exception)
        {
            ReportError(exception);
        }
    }

    public async Task<bool> SetStartKindAsync(ServiceRowViewModel row, ServiceStartKind kind)
    {
        if (!CanManage)
        {
            return false;
        }

        return await RunRowAsync(row, async () =>
        {
            await Task.Run(() => _services.SetStartKind(row.ServiceName, kind));
            if (kind == ServiceStartKind.Disabled)
            {
                await Task.Run(() => _services.Stop(row.ServiceName));
            }

            await RefreshRowAsync(row);
            Notice = L.Get("services.notice.mode");
            return true;
        });
    }

    public async Task<bool> StartAsync(ServiceRowViewModel row)
    {
        if (!CanManage)
        {
            return false;
        }

        return await RunRowAsync(row, async () =>
        {
            await Task.Run(() => _services.Start(row.ServiceName));
            await RefreshRowAsync(row);
            Notice = L.Get("services.notice.started");
            return true;
        });
    }

    public async Task<bool> StopAsync(ServiceRowViewModel row)
    {
        if (!CanManage)
        {
            return false;
        }

        return await RunRowAsync(row, async () =>
        {
            await Task.Run(() => _services.Stop(row.ServiceName));
            await RefreshRowAsync(row);
            Notice = L.Get("services.notice.stopped");
            return true;
        });
    }

    public async Task<bool> RestartAsync(ServiceRowViewModel row)
    {
        if (!CanManage)
        {
            return false;
        }

        return await RunRowAsync(row, async () =>
        {
            await Task.Run(() => _services.Restart(row.ServiceName));
            await RefreshRowAsync(row);
            Notice = L.Get("services.notice.restarted");
            return true;
        });
    }

    private async Task<bool> RunRowAsync(ServiceRowViewModel row, Func<Task<bool>> action)
    {
        row.SetBusy(true);
        ErrorMessage = null;
        Notice = null;
        try
        {
            return await action();
        }
        catch (Exception exception)
        {
            ReportError(exception);
            try
            {
                await RefreshRowAsync(row);
            }
            catch
            {
                // Keep the original error visible.
            }

            return false;
        }
        finally
        {
            row.SetBusy(false);
            if (CanManage)
            {
                await RefreshRowAsyncSafe(row);
            }
        }
    }

    private async Task RefreshRowAsync(ServiceRowViewModel row)
    {
        var status = await Task.Run(() => _services.GetStatus(row.ServiceName));
        row.Apply(status, CanManage);
    }

    private async Task RefreshRowAsyncSafe(ServiceRowViewModel row)
    {
        try
        {
            await RefreshRowAsync(row);
        }
        catch
        {
            // The action result and notice are already shown.
        }
    }

    private void ReportError(Exception exception)
    {
        _log.Error(nameof(ServicesViewModel), exception.Message, exception);
        ErrorMessage = exception.Message;
    }
}

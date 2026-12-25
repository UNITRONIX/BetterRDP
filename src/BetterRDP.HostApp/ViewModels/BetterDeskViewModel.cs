using BetterRDP.Core.Connector;
using BetterRDP.Core.Services;
using BetterRDP.WindowsHost.Connector;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterRDP.HostApp.ViewModels;

public partial class BetterDeskViewModel : ObservableObject
{
    private readonly ConnectorConfigStore _configStore;
    private readonly ConnectorStatusStore _statusStore;
    private readonly BetterDeskPairingClient _pairing;
    private readonly IAppLog _log;
    private readonly IOperatorSession _operator;

    public BetterDeskViewModel(
        ConnectorConfigStore configStore,
        ConnectorStatusStore statusStore,
        BetterDeskPairingClient pairing,
        IAppLog log,
        IOperatorSession operatorSession)
    {
        _configStore = configStore;
        _statusStore = statusStore;
        _pairing = pairing;
        _log = log;
        _operator = operatorSession;
        _operator.ModeChanged += (_, _) => NotifyCommandState();
        L.Current.LanguageChanged += (_, _) => _ = LoadAsync();
        DeviceName = Environment.MachineName;
    }

    [ObservableProperty]
    private string serverUrl = "";

    [ObservableProperty]
    private string pairingCode = "";

    [ObservableProperty]
    private string deviceName = "";

    [ObservableProperty]
    private string deviceId = "—";

    [ObservableProperty]
    private string fingerprint = "";

    [ObservableProperty]
    private bool paired;

    [ObservableProperty]
    private bool connected;

    [ObservableProperty]
    private bool enabled;

    [ObservableProperty]
    private int maxSessions = 4;

    [ObservableProperty]
    private string allowedAccounts = "";

    [ObservableProperty]
    private string connectionState = "—";

    [ObservableProperty]
    private string serviceState = "—";

    [ObservableProperty]
    private string engineCapability = "—";

    [ObservableProperty]
    private string activeSessions = "0";

    [ObservableProperty]
    private string lastError = "—";

    [ObservableProperty]
    private string updatedAt = "—";

    [ObservableProperty]
    private string? errorMessage;

    [ObservableProperty]
    private string? notice;

    [ObservableProperty]
    private string? operationProgress;

    [ObservableProperty]
    private bool isBusy;

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    public bool HasNotice => !string.IsNullOrEmpty(Notice);

    public bool HasOperationProgress => !string.IsNullOrEmpty(OperationProgress);

    public bool CanMutate => _operator.IsOperator && !IsBusy;

    public bool CanPair => CanMutate
        && !string.IsNullOrWhiteSpace(ServerUrl)
        && !string.IsNullOrWhiteSpace(PairingCode);

    public bool CanSave => CanMutate && Paired;

    public bool CanUnpair => CanMutate && Paired;

    public bool CanToggleEnabled => CanMutate && Paired;

    public bool CanRefresh => !IsBusy;

    public bool CanRestartService => CanMutate;

    public bool NeedsOperator => !_operator.IsOperator;

    public bool ShowPairingIdentity => Paired && !string.IsNullOrWhiteSpace(Fingerprint);

    partial void OnErrorMessageChanged(string? value) => OnPropertyChanged(nameof(HasError));

    partial void OnNoticeChanged(string? value) => OnPropertyChanged(nameof(HasNotice));

    partial void OnOperationProgressChanged(string? value) => OnPropertyChanged(nameof(HasOperationProgress));

    partial void OnPairedChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowPairingIdentity));
        NotifyCommandState();
    }

    partial void OnFingerprintChanged(string value) => OnPropertyChanged(nameof(ShowPairingIdentity));

    partial void OnServerUrlChanged(string value) => OnPropertyChanged(nameof(CanPair));

    partial void OnPairingCodeChanged(string value) => OnPropertyChanged(nameof(CanPair));

    partial void OnIsBusyChanged(bool value) => NotifyCommandState();

    public async Task LoadAsync()
    {
        try
        {
            ErrorMessage = null;
            await LoadCoreAsync();
        }
        catch (Exception exception)
        {
            ReportError(exception);
        }
    }

    public async Task<bool> PairAsync()
    {
        if (!CanPair)
        {
            return false;
        }

        ErrorMessage = null;
        Notice = null;
        if (IsConsoleEndpoint(ServerUrl))
        {
            ErrorMessage = L.Get("betterdesk.error.consoleaddress");
            return false;
        }
        IsBusy = true;
        OperationProgress = L.Get("betterdesk.pair.progress");
        try
        {
            var existing = _configStore.Load();
            HostIdentity identity;
            string deviceId;
            if (existing is not null && !string.IsNullOrWhiteSpace(existing.IdentityKeyPkcs8Base64))
            {
                try
                {
                    var pkcs8 = ConnectorIdentityProtection.UnprotectToPkcs8(existing);
                    identity = HostIdentity.ImportPkcs8(pkcs8);
                    Array.Clear(pkcs8);
                    deviceId = existing.DeviceId;
                }
                catch
                {
                    identity = HostIdentity.Create();
                    deviceId = ConnectorConfigStore.GenerateDeviceId();
                }
            }
            else
            {
                identity = HostIdentity.Create();
                deviceId = ConnectorConfigStore.GenerateDeviceId();
            }

            using (identity)
            {
                var response = await _pairing.PairAsync(
                    ServerUrl.Trim(),
                    PairingCode.Trim(),
                    deviceId,
                    string.IsNullOrWhiteSpace(DeviceName) ? Environment.MachineName : DeviceName.Trim(),
                    identity,
                    CancellationToken.None);
                if (!response.Success)
                {
                    ErrorMessage = L.Format("betterdesk.error.pairfailed", ("detail", response.Error ?? "?"));
                    return false;
                }

                var created = ConnectorConfigStore.CreatePaired(
                    ServerUrl,
                    response.DeviceId ?? deviceId,
                    string.IsNullOrWhiteSpace(DeviceName) ? Environment.MachineName : DeviceName.Trim(),
                    identity,
                    response.Fingerprint ?? identity.FingerprintHex);
                var config = existing is null
                    ? created
                    : created with
                    {
                        Enabled = existing.Enabled,
                        MaxSessions = existing.MaxSessions,
                        AllowedAccounts = existing.AllowedAccounts
                    };
                _configStore.Save(config);
                _statusStore.Write(new BetterDeskConnectorStatus(true, false, config.DeviceId, config.FingerprintHex));
                PairingCode = "";
                Notice = L.Get("betterdesk.notice.paired");
            }

            await RestartServiceBestEffortAsync();
            await LoadCoreAsync();
            return true;
        }
        catch (ArgumentException)
        {
            ErrorMessage = L.Get("betterdesk.error.invalidserver");
            return false;
        }
        catch (Exception exception)
        {
            ReportError(exception);
            return false;
        }
        finally
        {
            IsBusy = false;
            OperationProgress = null;
        }
    }

    private static bool IsConsoleEndpoint(string? serverUrl)
    {
        if (!Uri.TryCreate((serverUrl ?? string.Empty).Trim(), UriKind.Absolute, out var uri))
        {
            return false;
        }
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        {
            return false;
        }
        return uri.Port is 5000 or 5001 or 5443;
    }

    public async Task<bool> SaveAsync()
    {
        if (!CanSave)
        {
            return false;
        }

        ErrorMessage = null;
        Notice = null;
        if (MaxSessions is < 1 or > 32)
        {
            ErrorMessage = L.Get("betterdesk.error.sessionsrange");
            return false;
        }

        IsBusy = true;
        OperationProgress = L.Get("betterdesk.progress.save");
        try
        {
            var existing = _configStore.Load();
            if (existing is null)
            {
                Paired = false;
                return false;
            }

            var updated = existing with
            {
                MaxSessions = MaxSessions,
                AllowedAccounts = (AllowedAccounts ?? "").Trim()
            };
            _configStore.Save(updated);
            Notice = L.Get("betterdesk.notice.saved");
            await RestartServiceBestEffortAsync();
            await LoadCoreAsync();
            return true;
        }
        catch (Exception exception)
        {
            ReportError(exception);
            return false;
        }
        finally
        {
            IsBusy = false;
            OperationProgress = null;
        }
    }

    public async Task SetEnabledAsync(bool value)
    {
        if (!CanToggleEnabled || value == Enabled)
        {
            return;
        }

        ErrorMessage = null;
        Notice = null;
        IsBusy = true;
        try
        {
            var existing = _configStore.Load();
            if (existing is null)
            {
                Paired = false;
                return;
            }

            _configStore.Save(existing with { Enabled = value });
            Enabled = value;
            Notice = value ? L.Get("betterdesk.notice.enabled") : L.Get("betterdesk.notice.disabled");
            await RestartServiceBestEffortAsync();
            await LoadCoreAsync();
        }
        catch (Exception exception)
        {
            ReportError(exception);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task UnpairAsync()
    {
        if (!CanUnpair)
        {
            return;
        }

        ErrorMessage = null;
        Notice = null;
        IsBusy = true;
        OperationProgress = L.Get("betterdesk.progress.unpair");
        try
        {
            _configStore.Delete();
            Notice = L.Get("betterdesk.notice.unpaired");
            await RestartServiceBestEffortAsync();
            await LoadCoreAsync();
        }
        catch (Exception exception)
        {
            ReportError(exception);
        }
        finally
        {
            IsBusy = false;
            OperationProgress = null;
        }
    }

    public async Task RestartServiceAsync()
    {
        if (!CanRestartService)
        {
            return;
        }

        ErrorMessage = null;
        Notice = null;
        IsBusy = true;
        OperationProgress = L.Get("betterdesk.progress.restart");
        try
        {
            await RestartServiceBestEffortAsync();
            Notice = L.Get("betterdesk.notice.restarted");
            await LoadCoreAsync();
        }
        catch (Exception exception)
        {
            ReportError(exception);
        }
        finally
        {
            IsBusy = false;
            OperationProgress = null;
        }
    }

    private async Task LoadCoreAsync()
    {
        var config = await Task.Run(_configStore.Load);
        var status = await Task.Run(_statusStore.Read);
        var service = await Task.Run(ConnectorServiceControl.GetState);

        Paired = config is not null;
        if (config is not null)
        {
            ServerUrl = config.ServerUrl;
            DeviceName = config.DeviceName;
            DeviceId = config.DeviceId;
            Fingerprint = config.FingerprintHex;
            Enabled = config.Enabled;
            MaxSessions = config.MaxSessions is >= 1 and <= 32 ? config.MaxSessions : 4;
            AllowedAccounts = config.AllowedAccounts ?? "";
        }
        else
        {
            IfUnpaired();
        }

        Connected = status?.Connected ?? false;
        ConnectionState = Paired
            ? (Connected ? L.Get("betterdesk.state.connected") : L.Get("betterdesk.state.disconnected"))
            : L.Get("betterdesk.state.unpaired");
        ServiceState = service.Installed
            ? service.State
            : L.Get("betterdesk.service.notinstalled");
        EngineCapability = status?.EngineCapability ?? "—";
        ActiveSessions = (status?.ActiveSessions ?? 0).ToString();
        LastError = string.IsNullOrWhiteSpace(status?.LastError) ? "—" : status!.LastError!;
        UpdatedAt = status?.UpdatedAt is { } at ? at.ToLocalTime().ToString("g") : "—";
        NotifyCommandState();
    }

    private void IfUnpaired()
    {
        if (string.IsNullOrWhiteSpace(DeviceName)) DeviceName = Environment.MachineName;
        DeviceId = "—";
        Fingerprint = "";
        Enabled = false;
        MaxSessions = 4;
        AllowedAccounts = "";
    }

    private async Task RestartServiceBestEffortAsync()
    {
        var state = await Task.Run(ConnectorServiceControl.GetState);
        if (!state.Installed)
        {
            return;
        }

        try
        {
            await Task.Run(() => ConnectorServiceControl.Restart(TimeSpan.FromSeconds(15)));
        }
        catch (Exception exception)
        {
            _log.Warning(nameof(BetterDeskViewModel), "Connector service restart failed: " + exception.Message);
            ErrorMessage = L.Format("betterdesk.error.restart", ("detail", exception.Message));
        }
    }

    private void NotifyCommandState()
    {
        OnPropertyChanged(nameof(CanMutate));
        OnPropertyChanged(nameof(CanPair));
        OnPropertyChanged(nameof(CanSave));
        OnPropertyChanged(nameof(CanUnpair));
        OnPropertyChanged(nameof(CanToggleEnabled));
        OnPropertyChanged(nameof(CanRefresh));
        OnPropertyChanged(nameof(CanRestartService));
        OnPropertyChanged(nameof(NeedsOperator));
    }

    private void ReportError(Exception exception)
    {
        _log.Error(nameof(BetterDeskViewModel), exception.Message, exception);
        ErrorMessage = exception.Message;
    }
}

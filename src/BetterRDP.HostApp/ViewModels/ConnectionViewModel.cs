using System.Collections.ObjectModel;
using BetterRDP.Core.Models;
using BetterRDP.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterRDP.HostApp.ViewModels;

public partial class ConnectionViewModel : ObservableObject
{
    private readonly IHostRdpStatus _status;
    private readonly IConnectionProfileExporter _exporter;
    private readonly IAppLog _log;

    public ConnectionViewModel(IHostRdpStatus status, IConnectionProfileExporter exporter, IAppLog log)
    {
        _status = status;
        _exporter = exporter;
        _log = log;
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
    private string? errorMessage;

    [ObservableProperty]
    private string? notice;

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    public bool HasNotice => !string.IsNullOrEmpty(Notice);

    partial void OnErrorMessageChanged(string? value) => OnPropertyChanged(nameof(HasError));

    partial void OnNoticeChanged(string? value) => OnPropertyChanged(nameof(HasNotice));

    public async Task RefreshAsync()
    {
        try
        {
            var status = await _status.GetStatusAsync(CancellationToken.None);
            RemoteDesktopState = status.RemoteDesktopEnabled ? "Włączony" : "Wyłączony";
            ServiceState = status.TermServiceRunning ? "Działa" : "Zatrzymana";
            NlaState = status.NlaRequired ? "Wymagane" : "Wyłączone";
            FirewallState = status.FirewallAllowsPort switch
            {
                true => "Zezwala",
                false => "Brak reguły",
                _ => "Nieznany"
            };
            ListeningState = status.Listening ? "Nasłuchuje" : "Brak nasłuchu";
            Port = status.Port;
            PortText = status.Port.ToString();
            ReplaceAddresses(status);
            ErrorMessage = null;
        }
        catch (Exception exception)
        {
            ReportError(exception);
        }
    }

    public string BuildRdpFile() => _exporter.BuildRdpFile(RequireProfile());

    public string BuildMstscCommand() => _exporter.BuildMstscCommand(RequireProfile());

    public void SetNotice(string message) => Notice = message;

    public void ReportUiError(string message, Exception? exception = null)
    {
        _log.Error(nameof(ConnectionViewModel), message, exception);
        ErrorMessage = message;
    }

    private ConnectionProfile RequireProfile()
    {
        if (string.IsNullOrWhiteSpace(SelectedAddress))
        {
            throw new InvalidOperationException("Wybierz adres połączenia.");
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

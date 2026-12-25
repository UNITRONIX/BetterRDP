using BetterRDP.Core;
using BetterRDP.Core.Services;
using BetterRDP.HostApp.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BetterRDP.HostApp.Views;

public sealed partial class ServicesPage : Page
{
    private bool _syncing;

    public ServicesPage(ServicesViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Loaded += OnLoaded;
    }

    public ServicesViewModel ViewModel { get; }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        _syncing = true;
        try
        {
            await ViewModel.LoadAsync();
        }
        finally
        {
            _syncing = false;
        }
    }

    private async void CoreMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => await HandleModeChangedAsync(ViewModel.Core, CoreMode);

    private async void ConnectorMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => await HandleModeChangedAsync(ViewModel.Connector, ConnectorMode);

    private async Task HandleModeChangedAsync(ServiceRowViewModel row, ComboBox combo)
    {
        if (_syncing || combo.SelectedIndex < 0 || combo.SelectedIndex == row.StartModeIndex)
        {
            return;
        }

        var kind = row.SelectedStartKind(combo.SelectedIndex);
        if (kind == ServiceStartKind.Disabled)
        {
            var body = row.Kind == ServiceRowKind.Connector
                ? L.Get("services.dialog.disableconnector.body")
                : L.Get("services.dialog.disablecore.body");
            if (!await ConfirmAsync(L.Get("services.dialog.disable.title"), body, L.Get("services.dialog.disable.confirm")))
            {
                ResetSelection(row, combo);
                return;
            }
        }

        if (!await ViewModel.SetStartKindAsync(row, kind))
        {
            ResetSelection(row, combo);
        }
    }

    private async void CoreStart_Click(object sender, RoutedEventArgs e) => await ViewModel.StartAsync(ViewModel.Core);

    private async void CoreStop_Click(object sender, RoutedEventArgs e) => await ViewModel.StopAsync(ViewModel.Core);

    private async void CoreRestart_Click(object sender, RoutedEventArgs e)
    {
        if (await ConfirmAsync(
                L.Get("services.dialog.restartcore.title"),
                L.Get("services.dialog.restartcore.body"),
                L.Get("services.dialog.restart.confirm")))
        {
            await ViewModel.RestartAsync(ViewModel.Core);
        }
    }

    private async void ConnectorStart_Click(object sender, RoutedEventArgs e) => await ViewModel.StartAsync(ViewModel.Connector);

    private async void ConnectorStop_Click(object sender, RoutedEventArgs e)
    {
        if (await ConfirmAsync(
                L.Get("services.dialog.stopconnector.title"),
                L.Get("services.dialog.stopconnector.body"),
                L.Get("services.dialog.stop.confirm")))
        {
            await ViewModel.StopAsync(ViewModel.Connector);
        }
    }

    private async void ConnectorRestart_Click(object sender, RoutedEventArgs e)
    {
        if (await ConfirmAsync(
                L.Get("services.dialog.restartconnector.title"),
                L.Get("services.dialog.restartconnector.body"),
                L.Get("services.dialog.restart.confirm")))
        {
            await ViewModel.RestartAsync(ViewModel.Connector);
        }
    }

    private void ResetSelection(ServiceRowViewModel row, ComboBox combo)
    {
        _syncing = true;
        try
        {
            combo.SelectedIndex = row.StartModeIndex;
        }
        finally
        {
            _syncing = false;
        }
    }

    private async Task<bool> ConfirmAsync(string title, string body, string confirm)
    {
        if (Content.XamlRoot is null)
        {
            return false;
        }

        var dialog = new ContentDialog
        {
            Title = title,
            Content = body,
            PrimaryButtonText = confirm,
            CloseButtonText = L.Get("common.cancel"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = Content.XamlRoot
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }
}

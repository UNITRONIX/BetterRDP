using BetterRDP.HostApp.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace BetterRDP.HostApp.Views;

public sealed partial class BetterDeskPage : Page
{
    private bool _loading = true;

    public BetterDeskPage(BetterDeskViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Loaded += OnLoaded;
    }

    public BetterDeskViewModel ViewModel { get; }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        _loading = true;
        await ViewModel.LoadAsync();
        SyncControls();
        _loading = false;
    }

    private void SyncControls()
    {
        _loading = true;
        SessionsBox.Value = ViewModel.MaxSessions;
        EnabledToggle.IsOn = ViewModel.Enabled;
        _loading = false;
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.LoadAsync();
        SyncControls();
    }

    private async void Pair_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.PairAsync();
        SyncControls();
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.SaveAsync();
        SyncControls();
    }

    private async void EnabledToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading || EnabledToggle.IsOn == ViewModel.Enabled)
        {
            return;
        }

        await ViewModel.SetEnabledAsync(EnabledToggle.IsOn);
        SyncControls();
    }

    private void SessionsBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_loading || double.IsNaN(args.NewValue))
        {
            return;
        }

        ViewModel.MaxSessions = (int)Math.Round(args.NewValue);
    }

    private async void RestartService_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            Title = L.Get("betterdesk.dialog.restart.title"),
            Content = L.Get("betterdesk.dialog.restart.body"),
            PrimaryButtonText = L.Get("betterdesk.dialog.restart.confirm"),
            CloseButtonText = L.Get("common.cancel"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        await ViewModel.RestartServiceAsync();
        SyncControls();
    }

    private async void Unpair_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            Title = L.Get("betterdesk.dialog.unpair.title"),
            Content = L.Get("betterdesk.dialog.unpair.body"),
            PrimaryButtonText = L.Get("betterdesk.dialog.unpair.confirm"),
            CloseButtonText = L.Get("common.cancel"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        await ViewModel.UnpairAsync();
        SyncControls();
    }

    private void CopyFingerprint_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var package = new DataPackage();
            package.SetText(ViewModel.Fingerprint);
            Clipboard.SetContent(package);
            Clipboard.Flush();
            ViewModel.Notice = L.Get("betterdesk.notice.copied");
        }
        catch (Exception exception)
        {
            ViewModel.ErrorMessage = exception.Message;
        }
    }
}

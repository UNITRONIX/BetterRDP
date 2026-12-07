using BetterRDP.Core.Models;
using BetterRDP.HostApp.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BetterRDP.HostApp.Views;

public sealed partial class SettingsPage : Page
{
    private bool _loading = true;

    public SettingsPage(SettingsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Loaded += OnLoaded;
    }

    public SettingsViewModel ViewModel { get; }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        _loading = true;
        await ViewModel.LoadAsync();
        RefreshBox.Value = ViewModel.RefreshIntervalSeconds;
        StartupToggle.IsOn = ViewModel.LaunchAtStartup;
        TrayNotificationsToggle.IsOn = ViewModel.TrayNotificationsEnabled;
        PortBox.Value = ViewModel.Port;
        ThemeBox.SelectedIndex = ViewModel.Theme switch
        {
            AppTheme.Light => 1,
            AppTheme.Dark => 2,
            _ => 0
        };
        _loading = false;
    }

    private void RefreshBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_loading || double.IsNaN(args.NewValue))
        {
            return;
        }

        var seconds = (int)Math.Round(args.NewValue);
        if (seconds == ViewModel.RefreshIntervalSeconds)
        {
            return;
        }

        ViewModel.UpdateRefresh(seconds);
    }

    private void StartupToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading || StartupToggle.IsOn == ViewModel.LaunchAtStartup)
        {
            return;
        }

        ViewModel.UpdateStartup(StartupToggle.IsOn);
    }

    private void TrayNotificationsToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading || TrayNotificationsToggle.IsOn == ViewModel.TrayNotificationsEnabled)
        {
            return;
        }

        ViewModel.UpdateTrayNotifications(TrayNotificationsToggle.IsOn);
    }

    private void ThemeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ThemeBox.SelectedItem is not ComboBoxItem item || item.Tag is not string tag)
        {
            return;
        }

        var theme = tag switch
        {
            "Light" => AppTheme.Light,
            "Dark" => AppTheme.Dark,
            _ => AppTheme.Default
        };
        if (theme == ViewModel.Theme)
        {
            return;
        }

        ViewModel.UpdateTheme(theme);
    }

    private async void ApplyPort_Click(object sender, RoutedEventArgs e)
    {
        if (double.IsNaN(PortBox.Value))
        {
            return;
        }

        await ViewModel.ApplyPortAsync((int)Math.Round(PortBox.Value));
    }

    private async void Restart_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            Title = "Zrestartować Pulpit zdalny?",
            Content = "Aktywne połączenia RDP zostaną przerwane.",
            PrimaryButtonText = "Restart",
            CloseButtonText = "Anuluj",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.RestartListenerAsync();
        }
    }

    private void OpenLogs_Click(object sender, RoutedEventArgs e) => ViewModel.OpenLogFolder();

    private void RefreshLogs_Click(object sender, RoutedEventArgs e) => ViewModel.RefreshRecentErrors();
}

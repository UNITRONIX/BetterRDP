using BetterRDP.HostApp.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BetterRDP.HostApp.Views;

public sealed partial class EnginePage : Page
{
    public EnginePage(EngineViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Loaded += OnLoaded;
    }

    public EngineViewModel ViewModel { get; }

    private async void OnLoaded(object sender, RoutedEventArgs e) => await ViewModel.RefreshAsync();

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await ViewModel.RefreshAsync();

    private async void PrimaryAction_Click(object sender, RoutedEventArgs e)
    {
        switch (ViewModel.PrimaryAction)
        {
            case EnginePrimaryAction.Install:
                await ConfirmAndRunAsync(
                    PrimaryActionButton,
                    L.Get("engine.dialog.install.title"),
                    L.Get("engine.dialog.install.body"),
                    L.Get("engine.dialog.install.confirm"),
                    () => ViewModel.IsPrimaryActionStillAvailable(),
                    ViewModel.InstallAsync);
                break;
            case EnginePrimaryAction.Enable:
                await ConfirmAndRunAsync(
                    PrimaryActionButton,
                    L.Get("engine.dialog.enable.title"),
                    L.Get("engine.dialog.enable.body"),
                    L.Get("engine.dialog.enable.confirm"),
                    () => ViewModel.IsPrimaryActionStillAvailable(),
                    ViewModel.EnableAsync);
                break;
            case EnginePrimaryAction.Disable:
                await ConfirmAndRunAsync(
                    PrimaryActionButton,
                    L.Get("engine.dialog.disable.title"),
                    L.Get("engine.dialog.disable.body"),
                    L.Get("engine.dialog.disable.confirm"),
                    () => ViewModel.IsPrimaryActionStillAvailable(),
                    ViewModel.DisableAsync);
                break;
        }
    }

    private async void Update_Click(object sender, RoutedEventArgs e)
    {
        MoreButton.Flyout?.Hide();
        await ConfirmAndRunAsync(
            UpdateButton.Visibility == Visibility.Visible ? UpdateButton : MoreButton,
            L.Get("engine.dialog.update.title"),
            L.Get("engine.dialog.update.body"),
            L.Get("engine.dialog.update.confirm"),
            () => ViewModel.IsUpdateStillAvailable(),
            ViewModel.UpdateAsync);
    }

    private async void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        MoreButton.Flyout?.Hide();
        await ConfirmAndRunAsync(
            MoreButton,
            L.Get("engine.dialog.uninstall.title"),
            L.Get("engine.dialog.uninstall.body"),
            L.Get("engine.dialog.uninstall.confirm"),
            () => ViewModel.IsUninstallStillAvailable(),
            ViewModel.UninstallAsync);
    }

    private async Task ConfirmAndRunAsync(
        Control opener,
        string title,
        string impact,
        string confirmLabel,
        Func<bool> isStillAvailable,
        Func<Task<bool>> action)
    {
        if (!isStillAvailable())
        {
            ViewModel.Notice = null;
            await ShowInfoAsync(L.Get("engine.dialog.unavailable.title"), L.Get("engine.dialog.unavailable.body"));
            RestoreFocus(opener);
            return;
        }

        var confirmed = await ConfirmAsync(title, impact, confirmLabel);
        RestoreFocus(opener);
        if (!confirmed)
        {
            return;
        }

        if (!isStillAvailable())
        {
            await ShowInfoAsync(L.Get("engine.dialog.unavailable.title"), L.Get("engine.dialog.unavailable.body"));
            RestoreFocus(opener);
            return;
        }

        var succeeded = await action();
        RestoreFocus(FindFocusTarget(opener));
        if (!succeeded && ViewModel.HasError)
        {
            await ShowInfoAsync(L.Get("engine.dialog.failed.title"), ViewModel.ErrorMessage!);
            RestoreFocus(FindFocusTarget(opener));
        }
    }

    private async Task<bool> ConfirmAsync(string title, string impact, string confirmLabel)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = impact,
            PrimaryButtonText = confirmLabel,
            CloseButtonText = L.Get("common.cancel"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };

        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private async Task ShowInfoAsync(string title, string message)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = message,
            CloseButtonText = L.Get("common.ok"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };
        await dialog.ShowAsync();
    }

    private Control FindFocusTarget(Control preferred)
    {
        if (preferred.IsLoaded
            && preferred.Visibility == Visibility.Visible
            && preferred.IsEnabled
            && preferred.IsTabStop)
        {
            return preferred;
        }

        if (PrimaryActionButton.IsLoaded
            && PrimaryActionButton.Visibility == Visibility.Visible
            && PrimaryActionButton.IsEnabled)
        {
            return PrimaryActionButton;
        }

        if (RefreshButton.IsLoaded && RefreshButton.IsEnabled)
        {
            return RefreshButton;
        }

        return RefreshButton;
    }

    private static void RestoreFocus(Control target)
    {
        if (!target.IsLoaded)
        {
            return;
        }

        target.Focus(FocusState.Programmatic);
    }
}

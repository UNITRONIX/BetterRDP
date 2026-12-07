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

    private async void Enable_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            Title = "Włączyć silnik (wyłączyć limit sesji)?",
            Content = "TermService zacznie ładować BetterRDP.SessionEngine.dll. Aktywne sesje RDP mogą zostać przerwane.",
            PrimaryButtonText = "Włącz",
            CloseButtonText = "Anuluj",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.EnableAsync();
        }
    }

    private async void Disable_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            Title = "Wyłączyć silnik (przywrócić limit)?",
            Content = "Przywróci zapisany oryginalny ServiceDll (termsrv), zrestartuje TermService i sprawdzi, że usługa działa. Pliki silnika zostają — bezpieczne przed Windows Update.",
            PrimaryButtonText = "Wyłącz",
            CloseButtonText = "Anuluj",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.DisableAsync();
        }
    }

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            Title = "Zainstalować silnik?",
            Content = "BetterRDP skopiuje pliki, podmieni ServiceDll TermService i zrestartuje usługę. Aktywne sesje RDP mogą zostać przerwane.",
            PrimaryButtonText = "Zainstaluj",
            CloseButtonText = "Anuluj",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.InstallAsync();
        }
    }

    private async void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            Title = "Odinstalować silnik?",
            Content = "ServiceDll wróci do termsrv.dll, TermService zostanie zrestartowany, a pliki silnika usunięte.",
            PrimaryButtonText = "Odinstaluj",
            CloseButtonText = "Anuluj",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.UninstallAsync();
        }
    }
}

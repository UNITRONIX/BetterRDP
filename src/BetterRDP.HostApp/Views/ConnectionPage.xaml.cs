using BetterRDP.HostApp.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace BetterRDP.HostApp.Views;

public sealed partial class ConnectionPage : Page
{
    public ConnectionPage(ConnectionViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Loaded += OnLoaded;
    }

    public ConnectionViewModel ViewModel { get; }

    private async void OnLoaded(object sender, RoutedEventArgs e) => await ViewModel.RefreshAsync();

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await ViewModel.RefreshAsync();

    private async void Enable_Click(object sender, RoutedEventArgs e)
        => await ViewModel.EnableRemoteDesktopAsync();

    private async void StartTermService_Click(object sender, RoutedEventArgs e)
        => await ViewModel.StartTermServiceAsync();

    private async void Disable_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            Title = L.Get("connection.dialog.disable.title"),
            Content = L.Get("connection.dialog.disable.body"),
            PrimaryButtonText = L.Get("common.disable"),
            CloseButtonText = L.Get("common.cancel"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        await ViewModel.DisableRemoteDesktopAsync();
    }

    private async void Firewall_Click(object sender, RoutedEventArgs e)
        => await ViewModel.OpenFirewallAsync();

    private async void Diagnose_Click(object sender, RoutedEventArgs e)
        => await ViewModel.DiagnoseAsync();

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var contents = ViewModel.BuildRdpFile();
            var picker = new FileSavePicker
            {
                SuggestedFileName = $"{Environment.MachineName}.rdp",
                SuggestedStartLocation = PickerLocationId.Desktop
            };
            picker.FileTypeChoices.Add(L.Get("connection.picker.rdp"), [".rdp"]);
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.MainWindow));
            var file = await picker.PickSaveFileAsync();
            if (file is null)
            {
                return;
            }

            await FileIO.WriteTextAsync(file, contents);
            ViewModel.SetNotice(L.Format("connection.notice.saved", ("name", file.Name)));
        }
        catch (Exception exception)
        {
            ViewModel.SetNotice("");
            ViewModel.ReportUiError(exception.Message, exception);
        }
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var package = new DataPackage();
            package.SetText(ViewModel.BuildMstscCommand());
            Clipboard.SetContent(package);
            Clipboard.Flush();
            ViewModel.SetNotice(L.Get("connection.notice.copied"));
        }
        catch (Exception exception)
        {
            ViewModel.ReportUiError(exception.Message, exception);
        }
    }
}

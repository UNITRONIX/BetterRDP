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
            picker.FileTypeChoices.Add("Połączenie pulpitu zdalnego", [".rdp"]);
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.MainWindow));
            var file = await picker.PickSaveFileAsync();
            if (file is null)
            {
                return;
            }

            await FileIO.WriteTextAsync(file, contents);
            ViewModel.SetNotice($"Zapisano {file.Name}.");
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
            ViewModel.SetNotice("Skopiowano polecenie mstsc.");
        }
        catch (Exception exception)
        {
            ViewModel.ReportUiError(exception.Message, exception);
        }
    }
}

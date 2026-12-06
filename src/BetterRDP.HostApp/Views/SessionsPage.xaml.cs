using BetterRDP.HostApp.ViewModels;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BetterRDP.HostApp.Views;

public sealed partial class SessionsPage : Page
{
    private DispatcherQueueTimer? _timer;
    private int _intervalSeconds;

    public SessionsPage(SessionsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public SessionsViewModel ViewModel { get; }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        await ViewModel.RefreshAsync();
        EnsureTimer();
        _timer?.Start();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => _timer?.Stop();

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await ViewModel.RefreshAsync();

    private async void OnDisconnect(object sender, SessionItemViewModel session)
    {
        if (await ConfirmAsync("Rozłączyć sesję?", Describe(session, "Użytkownik zostanie odłączony od pulpitu. Sesja zostanie w pamięci.")))
        {
            await ViewModel.DisconnectAsync(session.SessionId);
        }
    }

    private async void OnLogoff(object sender, SessionItemViewModel session)
    {
        if (await ConfirmAsync("Wylogować sesję?", Describe(session, "Niezapisana praca w tej sesji może zostać utracona.")))
        {
            await ViewModel.LogoffAsync(session.SessionId);
        }
    }

    private async void OnMessage(object sender, SessionItemViewModel session)
    {
        var titleBox = new TextBox { Header = "Tytuł", Text = "BetterRDP" };
        var bodyBox = new TextBox
        {
            Header = "Treść",
            AcceptsReturn = true,
            Height = 96,
            TextWrapping = TextWrapping.Wrap
        };
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(titleBox);
        panel.Children.Add(bodyBox);
        var dialog = new ContentDialog
        {
            Title = $"Wiadomość · {session.UserName}",
            Content = panel,
            PrimaryButtonText = "Wyślij",
            CloseButtonText = "Anuluj",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.SendMessageAsync(session.SessionId, titleBox.Text, bodyBox.Text);
        }
    }

    private async Task<bool> ConfirmAsync(string title, string message)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = message,
            PrimaryButtonText = "Kontynuuj",
            CloseButtonText = "Anuluj",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private static string Describe(SessionItemViewModel session, string action)
    {
        var current = session.IsCurrent ? " To jest sesja, w której działa BetterRDP." : "";
        return $"{session.UserName}, id {session.SessionId}. {action}{current}";
    }

    private void EnsureTimer()
    {
        _intervalSeconds = ViewModel.RefreshIntervalSeconds;
        if (_timer is not null)
        {
            _timer.Interval = TimeSpan.FromSeconds(_intervalSeconds);
            return;
        }

        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(_intervalSeconds);
        _timer.IsRepeating = true;
        _timer.Tick += async (_, _) =>
        {
            var desired = ViewModel.RefreshIntervalSeconds;
            if (desired != _intervalSeconds && _timer is not null)
            {
                _intervalSeconds = desired;
                _timer.Interval = TimeSpan.FromSeconds(desired);
            }

            await ViewModel.RefreshAsync();
        };
    }
}

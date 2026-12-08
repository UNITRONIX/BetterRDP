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
        if (await ConfirmAsync(L.Get("sessions.disconnect.title"), Describe(session, L.Get("sessions.disconnect.body"))))
        {
            await ViewModel.DisconnectAsync(session.SessionId);
        }
    }

    private async void OnLogoff(object sender, SessionItemViewModel session)
    {
        if (await ConfirmAsync(L.Get("sessions.logoff.title"), Describe(session, L.Get("sessions.logoff.body"))))
        {
            await ViewModel.LogoffAsync(session.SessionId);
        }
    }

    private async void OnMessage(object sender, SessionItemViewModel session)
    {
        var titleBox = new TextBox { Header = L.Get("sessions.message.subject"), Text = "BetterRDP" };
        var bodyBox = new TextBox
        {
            Header = L.Get("sessions.message.bodyheader"),
            AcceptsReturn = true,
            Height = 96,
            TextWrapping = TextWrapping.Wrap
        };
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(titleBox);
        panel.Children.Add(bodyBox);
        var dialog = new ContentDialog
        {
            Title = L.Format("sessions.message.title", ("user", session.UserName)),
            Content = panel,
            PrimaryButtonText = L.Get("sessions.message.send"),
            CloseButtonText = L.Get("common.cancel"),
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
            PrimaryButtonText = L.Get("common.continue"),
            CloseButtonText = L.Get("common.cancel"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private static string Describe(SessionItemViewModel session, string action)
    {
        return session.IsCurrent
            ? L.Format(
                "sessions.confirm.current",
                ("user", session.UserName),
                ("id", session.SessionId),
                ("action", action))
            : L.Format(
                "sessions.confirm.summary",
                ("user", session.UserName),
                ("id", session.SessionId),
                ("action", action));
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

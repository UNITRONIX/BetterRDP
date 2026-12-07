using System.Runtime.InteropServices;
using BetterRDP.Core.Services;
using BetterRDP.HostApp.Services;
using BetterRDP.HostApp.ViewModels;
using BetterRDP.HostApp.Views;
using BetterRDP.WindowsHost.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Graphics;
using WinRT.Interop;

namespace BetterRDP.HostApp;

public sealed partial class MainWindow : Window
{
    private readonly Dictionary<string, Page> _pages = new(StringComparer.Ordinal);
    private AppWindow? _appWindow;
    private HostEventWatcher? _watcher;
    private bool _navigationReady;
    private bool _exitRequested;
    private bool _trayReady;

    public OperatorModeViewModel Operator { get; }

    public MainWindow()
    {
        Operator = App.Services.GetRequiredService<OperatorModeViewModel>();
        Operator.ConfirmElevatedFallbackAsync = ConfirmElevatedOperatorFallbackAsync;
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        App.Services.GetRequiredService<IThemeApplier>().Attach(this);
        var settings = App.Services.GetRequiredService<IAppSettingsStore>().Load();
        App.Services.GetRequiredService<IThemeApplier>().Apply(settings.Theme);
        Resize();
        ConfigureWindowChrome();
        Activated += OnFirstActivated;
    }

    private async void OperatorToggle_Click(object sender, RoutedEventArgs e)
        => await Operator.ToggleAsync();

    private async Task<bool> ConfirmElevatedOperatorFallbackAsync(string reason)
    {
        var dialog = new ContentDialog
        {
            Title = "Hasło wymaga zmiany",
            Content = reason
                + Environment.NewLine
                + Environment.NewLine
                + "BetterRDP już działa z uprawnieniami administratora. "
                + "Możesz odblokować tryb operatora bez ponownego LogonUser.",
            PrimaryButtonText = "Odblokuj operatora",
            CloseButtonText = "Anuluj",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = Content.XamlRoot
        };

        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private void Root_PointerMoved(object sender, PointerRoutedEventArgs e)
        => Operator.NoteActivity();

    private void Root_KeyDown(object sender, KeyRoutedEventArgs e)
        => Operator.NoteActivity();

    private void OnFirstActivated(object sender, WindowActivatedEventArgs args)
    {
        Activated -= OnFirstActivated;
        _navigationReady = true;
        if (App.Services.GetService<OperatorSessionService>() is { } operatorSession)
        {
            operatorSession.OwnerHwnd = WindowNative.GetWindowHandle(this);
        }

        if (Nav.MenuItems.Count > 0)
        {
            Nav.SelectedItem = Nav.MenuItems[0];
        }

        EnsureTray();
    }

    private void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (!_navigationReady)
        {
            return;
        }

        if (args.IsSettingsSelected)
        {
            Show("settings");
            return;
        }

        if (args.SelectedItem is NavigationViewItem item && item.Tag is string tag)
        {
            Show(tag);
        }
    }

    private void Show(string tag)
    {
        if (!_pages.TryGetValue(tag, out var page))
        {
            page = CreatePage(tag);
            _pages[tag] = page;
        }

        ContentFrame.Content = page;
    }

    private static Page CreatePage(string tag) => tag switch
    {
        "users" => new UsersPage(App.Services.GetRequiredService<UsersViewModel>()),
        "connection" => new ConnectionPage(App.Services.GetRequiredService<ConnectionViewModel>()),
        "engine" => new EnginePage(App.Services.GetRequiredService<EngineViewModel>()),
        "settings" => new SettingsPage(App.Services.GetRequiredService<SettingsViewModel>()),
        _ => new SessionsPage(App.Services.GetRequiredService<SessionsViewModel>())
    };

    private void Resize()
    {
        var hwnd = WindowNative.GetWindowHandle(this);
        var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
        var dpi = GetDpiForWindow(hwnd);
        if (dpi < 96)
        {
            dpi = 96;
        }

        var scale = dpi / 96.0;
        _appWindow = AppWindow.GetFromWindowId(windowId);
        _appWindow.Resize(new SizeInt32((int)(1320 * scale), (int)(860 * scale)));
    }

    private void ConfigureWindowChrome()
    {
        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "BetterRDP.ico");
        _appWindow ??= AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(WindowNative.GetWindowHandle(this)));
        if (File.Exists(iconPath))
        {
            _appWindow.SetIcon(iconPath);
        }

        _appWindow.Closing += OnClosing;
    }

    private void EnsureTray()
    {
        if (_trayReady)
        {
            return;
        }

        _trayReady = true;
        try
        {
            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "BetterRDP.ico");
            if (File.Exists(iconPath))
            {
                AppTrayIcon.Icon?.Dispose();
                AppTrayIcon.Icon = new System.Drawing.Icon(iconPath, 32, 32);
            }

            var show = new XamlUICommand();
            show.ExecuteRequested += (_, _) => DispatcherQueue.TryEnqueue(ShowFromTrayCore);
            var exit = new XamlUICommand();
            exit.ExecuteRequested += (_, _) => DispatcherQueue.TryEnqueue(ExitFromTrayCore);

            var menu = new MenuFlyout();
            menu.Items.Add(new MenuFlyoutItem { Text = "Pokaż", Command = show });
            menu.Items.Add(new MenuFlyoutItem { Text = "Zamknij aplikację", Command = exit });

            AppTrayIcon.LeftClickCommand = show;
            AppTrayIcon.DoubleClickCommand = show;
            AppTrayIcon.ContextFlyout = menu;
            AppTrayIcon.ForceCreate(enablesEfficiencyMode: false);

            var tray = App.Services.GetRequiredService<ITrayNotifier>();
            if (tray is TrayNotifier notifier)
            {
                notifier.Attach(AppTrayIcon);
            }

            _watcher = new HostEventWatcher(
                App.Services.GetRequiredService<ISessionMonitor>(),
                App.Services.GetRequiredService<ISessionHostEngine>(),
                App.Services.GetRequiredService<IAppSettingsStore>(),
                tray,
                DispatcherQueue);
            _watcher.Start();
        }
        catch (Exception ex)
        {
            App.Services.GetRequiredService<IAppLog>().Error(nameof(MainWindow), $"Ikona zasobnika: {ex.Message}", ex);
        }
    }

    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_exitRequested)
        {
            _watcher?.Stop();
            try
            {
                AppTrayIcon.Dispose();
            }
            catch
            {
                // Ignore tray teardown failures during exit.
            }

            return;
        }

        args.Cancel = true;
        sender.Hide();
    }

    /// <summary>
    /// Restores the main window when the user launches a second process or clicks the tray icon.
    /// </summary>
    internal void BringToForeground() => ShowFromTrayCore();

    private void ShowFromTrayCore()
    {
        if (_appWindow?.Presenter is OverlappedPresenter presenter &&
            presenter.State == OverlappedPresenterState.Minimized)
        {
            presenter.Restore();
        }

        _appWindow?.Show();
        Activate();

        var hwnd = WindowNative.GetWindowHandle(this);
        if (hwnd != IntPtr.Zero)
        {
            _ = SetForegroundWindow(hwnd);
        }
    }

    private void ExitFromTrayCore()
    {
        _exitRequested = true;
        _watcher?.Stop();
        try
        {
            AppTrayIcon.Dispose();
        }
        catch
        {
            // Ignore tray teardown failures during exit.
        }

        Close();
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}

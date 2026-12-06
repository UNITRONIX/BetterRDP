using System.Runtime.InteropServices;
using BetterRDP.Core.Services;
using BetterRDP.HostApp.Services;
using BetterRDP.HostApp.ViewModels;
using BetterRDP.HostApp.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;
using WinRT.Interop;

namespace BetterRDP.HostApp;

public sealed partial class MainWindow : Window
{
    private readonly Dictionary<string, Page> _pages = new(StringComparer.Ordinal);
    private AppWindow? _appWindow;
    private TrayIconService? _tray;
    private bool _navigationReady;
    private bool _exitRequested;

    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        App.Services.GetRequiredService<IThemeApplier>().Attach(this);
        var settings = App.Services.GetRequiredService<IAppSettingsStore>().Load();
        App.Services.GetRequiredService<IThemeApplier>().Apply(settings.Theme);
        Resize();
        ConfigureShell();
        Activated += OnFirstActivated;
    }

    public void ShowFromTray()
    {
        DispatcherQueue.TryEnqueue(ShowFromTrayCore);
    }

    public void ExitFromTray()
    {
        DispatcherQueue.TryEnqueue(ExitFromTrayCore);
    }

    private void OnFirstActivated(object sender, WindowActivatedEventArgs args)
    {
        Activated -= OnFirstActivated;
        _navigationReady = true;
        if (Nav.MenuItems.Count > 0)
        {
            Nav.SelectedItem = Nav.MenuItems[0];
        }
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

    private void ConfigureShell()
    {
        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "BetterRDP.ico");
        _appWindow ??= AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(WindowNative.GetWindowHandle(this)));
        if (File.Exists(iconPath))
        {
            _appWindow.SetIcon(iconPath);
        }

        _appWindow.Closing += OnClosing;
        _tray = new TrayIconService(iconPath, ShowFromTray, ExitFromTray);
        _tray.Create();
    }

    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_exitRequested)
        {
            _tray?.Dispose();
            return;
        }

        args.Cancel = true;
        sender.Hide();
    }

    private void ShowFromTrayCore()
    {
        if (_appWindow?.Presenter is OverlappedPresenter presenter &&
            presenter.State == OverlappedPresenterState.Minimized)
        {
            presenter.Restore();
        }

        _appWindow?.Show();
        Activate();
    }

    private void ExitFromTrayCore()
    {
        _exitRequested = true;
        _tray?.Dispose();
        _tray = null;
        Close();
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
}

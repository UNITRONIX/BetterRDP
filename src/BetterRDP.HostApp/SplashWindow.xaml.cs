using System.Reflection;
using System.Runtime.InteropServices;
using BetterRDP.HostApp.Services;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;
using WinRT.Interop;

namespace BetterRDP.HostApp;

public sealed partial class SplashWindow : Window
{
    private static readonly TimeSpan RevealDuration = TimeSpan.FromMilliseconds(1100);
    private static readonly TimeSpan HoldAfterReveal = TimeSpan.FromMilliseconds(650);

    private AppWindow? _appWindow;
    private bool _started;
    private DispatcherTimer? _timer;
    private DateTimeOffset _animStart;

    public event EventHandler? Completed;

    public SplashWindow()
    {
        InitializeComponent();
        SystemBackdrop = null;
        ExtendsContentIntoTitleBar = true;
        BindVersionInfo();
        ConfigureChrome();
        Root.Loaded += OnRootLoaded;
        Activated += OnActivatedOnce;
    }

    private void BindVersionInfo()
    {
        var asm = Assembly.GetExecutingAssembly();
        var informational = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var fileVersion = asm.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version;
        var assemblyVersion = asm.GetName().Version;

        var version = informational ?? fileVersion ?? assemblyVersion?.ToString(3) ?? "0.1.0";
        var plus = version.IndexOf('+', StringComparison.Ordinal);
        var displayVersion = plus >= 0 ? version[..plus] : version;
        var buildMeta = plus >= 0 ? version[(plus + 1)..] : null;

        VersionText.Text = $"Wersja {displayVersion}";
        BuildText.Text = !string.IsNullOrWhiteSpace(buildMeta)
            ? $"Build {buildMeta}"
            : $"Build {fileVersion ?? assemblyVersion?.ToString() ?? displayVersion}";
    }

    private void OnActivatedOnce(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated)
        {
            return;
        }

        Activated -= OnActivatedOnce;
        WindowActivation.BringToFront(this, alwaysOnTop: true);
    }

    private void ConfigureChrome()
    {
        var hwnd = WindowNative.GetWindowHandle(this);
        var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
        _appWindow = AppWindow.GetFromWindowId(windowId);

        if (_appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsAlwaysOnTop = true;
        }

        ApplyWindowChrome(hwnd);
        ResizeAndCenter(620, 340);

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "BetterRDP.ico");
        if (File.Exists(iconPath))
        {
            _appWindow.SetIcon(iconPath);
        }
    }

    private static void ApplyWindowChrome(IntPtr hwnd)
    {
        var style = GetWindowLong(hwnd, GwlStyle);
        style &= ~(WsCaption | WsThickFrame | WsSystemMenu | WsMinimizeBox | WsMaximizeBox);
        _ = SetWindowLong(hwnd, GwlStyle, style);

        var backdropType = DwmSbtNone;
        _ = DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref backdropType, sizeof(int));

        var corner = DwmWcpRound;
        _ = DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref corner, sizeof(int));

        var borderColor = DwmwaColorNone;
        _ = DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref borderColor, sizeof(uint));
    }

    private void ResizeAndCenter(int widthPx, int heightPx)
    {
        if (_appWindow is null)
        {
            return;
        }

        var hwnd = WindowNative.GetWindowHandle(this);
        var dpi = GetDpiForWindow(hwnd);
        if (dpi < 96)
        {
            dpi = 96;
        }

        var scale = dpi / 96.0;
        var size = new SizeInt32((int)Math.Ceiling(widthPx * scale), (int)Math.Ceiling(heightPx * scale));
        _appWindow.Resize(size);

        var display = DisplayArea.GetFromWindowId(_appWindow.Id, DisplayAreaFallback.Primary);
        var work = display.WorkArea;
        _appWindow.Move(new PointInt32(
            work.X + (work.Width - size.Width) / 2,
            work.Y + (work.Height - size.Height) / 2));
    }

    public void ShowForeground() => WindowActivation.BringToFront(this, alwaysOnTop: true);

    private void OnRootLoaded(object sender, RoutedEventArgs e)
    {
        Root.Loaded -= OnRootLoaded;
        WindowActivation.BringToFront(this, alwaysOnTop: true);
        if (_started)
        {
            return;
        }

        _started = true;
        StartRevealAnimation();
    }

    private void StartRevealAnimation()
    {
        StatusText.Text = "Ładowanie…";
        _animStart = DateTimeOffset.UtcNow;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _timer.Tick += OnAnimTick;
        _timer.Start();
    }

    private async void OnAnimTick(object? sender, object e)
    {
        var elapsed = DateTimeOffset.UtcNow - _animStart;
        var t = Math.Clamp(elapsed.TotalMilliseconds / RevealDuration.TotalMilliseconds, 0, 1);
        var eased = 1 - Math.Pow(1 - t, 3);
        SharpLogo.Opacity = eased;
        BlurredLogo.Opacity = 1 - eased;

        if (t < 1)
        {
            return;
        }

        _timer?.Stop();
        _timer = null;
        SharpLogo.Opacity = 1;
        BlurredLogo.Opacity = 0;
        StatusText.Text = "Gotowe";

        await Task.Delay(HoldAfterReveal);
        FinishSplash();
    }

    private void FinishSplash()
    {
        _timer?.Stop();
        _timer = null;
        Completed?.Invoke(this, EventArgs.Empty);
    }

    public void CloseSplash()
    {
        _timer?.Stop();
        _timer = null;
        Close();
    }

    private const int GwlStyle = -16;
    private const int WsCaption = 0x00C00000;
    private const int WsThickFrame = 0x00040000;
    private const int WsSystemMenu = 0x00080000;
    private const int WsMinimizeBox = 0x00020000;
    private const int WsMaximizeBox = 0x00010000;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaBorderColor = 34;
    private const int DwmwaSystemBackdropType = 38;
    private const int DwmWcpRound = 2;
    private const int DwmSbtNone = 1;
    private const uint DwmwaColorNone = 0xFFFFFFFE;

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref uint pvAttribute, int cbAttribute);
}

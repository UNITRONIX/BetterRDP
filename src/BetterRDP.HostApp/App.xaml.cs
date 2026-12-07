using BetterRDP.HostApp.Services;
using BetterRDP.HostApp.ViewModels;
using BetterRDP.WindowsHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;

namespace BetterRDP.HostApp;

public partial class App : Application
{
    public static IServiceProvider Services { get; private set; } = null!;

    public static Window MainWindow { get; private set; } = null!;

    private Window? _window;
    private SplashWindow? _splash;

    public App()
    {
        InitializeComponent();
        Services = ConfigureServices();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _splash = new SplashWindow();
        _window = _splash;
        _splash.Completed += OnSplashCompleted;
        _splash.ShowForeground();
    }

    private void OnSplashCompleted(object? sender, EventArgs e)
    {
        if (_splash is not null)
        {
            _splash.Completed -= OnSplashCompleted;
        }

        var main = new MainWindow();
        MainWindow = main;
        _window = main;
        WindowActivation.BringToFront(main, alwaysOnTop: false);

        _splash?.CloseSplash();
        _splash = null;
    }

    private static ServiceProvider ConfigureServices()
    {
        var services = new ServiceCollection();
        services.AddBetterRdpWindowsHost();
        services.AddSingleton<IThemeApplier, ThemeApplier>();
        services.AddSingleton<SessionsViewModel>();
        services.AddSingleton<UsersViewModel>();
        services.AddSingleton<ConnectionViewModel>();
        services.AddSingleton<EngineViewModel>();
        services.AddSingleton<SettingsViewModel>();
        return services.BuildServiceProvider();
    }
}

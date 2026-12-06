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

    public App()
    {
        InitializeComponent();
        Services = ConfigureServices();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new MainWindow();
        MainWindow = _window;
        _window.Activate();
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

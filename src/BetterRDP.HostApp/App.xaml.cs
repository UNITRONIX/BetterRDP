using BetterRDP.Core.Localization;
using BetterRDP.Core.Services;
using BetterRDP.HostApp.Services;
using BetterRDP.HostApp.ViewModels;
using BetterRDP.WindowsHost;
using BetterRDP.WindowsHost.Connector;
using BetterRDP.WindowsHost.Settings;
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
        UnhandledException += OnUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        Services.GetRequiredService<IAppLog>().Info(nameof(App), L.Get("app.starting"));
        try
        {
            var policies = Services.GetRequiredService<IHostPolicyStore>();
            if (!policies.Exists())
            {
                var legacy = Services.GetRequiredService<IAppSettingsStore>().Load();
                policies.Save(LegacyPolicyMigration.FromLegacy(legacy), Environment.UserName);
            }
        }
        catch (Exception exception)
        {
            Services.GetRequiredService<IAppLog>().Warning(nameof(App), "Legacy policy migration failed: " + exception.Message);
        }

        try
        {
            Services.GetRequiredService<IStartupRegistration>().RemoveLegacyUserLoginEntry();
        }
        catch (Exception exception)
        {
            Services.GetRequiredService<IAppLog>().Warning(nameof(App), exception.Message);
        }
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
        var catalog = LanguageCatalog.Load(LanguageCatalog.DefaultDirectory);
        catalog.SetLanguage(new JsonAppSettingsStore().Load().Language);
        L.Current = catalog;

        var services = new ServiceCollection();
        services.AddSingleton<ILocalizer>(catalog);
        services.AddBetterRdpWindowsHost();
        services.AddSingleton<IThemeApplier, ThemeApplier>();
        services.AddSingleton<ITrayNotifier, TrayNotifier>();
        services.AddSingleton<OperatorModeViewModel>();
        services.AddSingleton<SessionsViewModel>();
        services.AddSingleton<UsersViewModel>();
        services.AddSingleton<ConnectionViewModel>();
        services.AddSingleton<EngineViewModel>();
        services.AddSingleton<ConnectorConfigStore>();
        services.AddSingleton<ConnectorStatusStore>();
        services.AddSingleton<BetterDeskPairingClient>();
        services.AddSingleton<BetterDeskViewModel>();
        services.AddSingleton<ServicesViewModel>();
        services.AddSingleton<SettingsViewModel>();
        return services.BuildServiceProvider();
    }

    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        TryLog("UnhandledException", e.Exception);
        e.Handled = true;
    }

    private static void OnDomainUnhandledException(object sender, System.UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception exception)
        {
            TryLog("AppDomain.UnhandledException", exception);
        }
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        TryLog("TaskScheduler.UnobservedTaskException", e.Exception);
        e.SetObserved();
    }

    private static void TryLog(string source, Exception exception)
    {
        try
        {
            Services.GetRequiredService<IAppLog>().Error(source, exception.Message, exception);
        }
        catch
        {
            // Ignore logging failures during crash paths.
        }
    }
}
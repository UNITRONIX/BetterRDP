using BetterRDP.Core;
using BetterRDP.WindowsHost.Settings;

namespace BetterRDP.WindowsHost.Tests;

public sealed class ServiceStartupRegistrationTests
{
    [Fact]
    public void IsEnabled_is_true_only_for_automatic_start()
    {
        var services = new FakeServices { Start = BackgroundServiceStart.Automatic };
        var registration = new ServiceStartupRegistration(services, new FakeLegacy());

        Assert.True(registration.IsEnabled());

        services.Start = BackgroundServiceStart.Other;
        Assert.False(registration.IsEnabled());

        services.Start = BackgroundServiceStart.Missing;
        Assert.False(registration.IsEnabled());
    }

    [Fact]
    public void SetEnabled_true_installs_automatic_service_and_removes_legacy_run_key()
    {
        var path = Path.Combine(Path.GetTempPath(), "BetterRDP-startup-" + Guid.NewGuid().ToString("N") + ".exe");
        File.WriteAllText(path, "test");
        try
        {
            var services = new FakeServices();
            var legacy = new FakeLegacy();
            var registration = new ServiceStartupRegistration(services, legacy);

            registration.SetEnabled(true, path);

            Assert.Equal(BetterRdpBackgroundService.Name, services.EnabledName);
            Assert.Equal(path, services.BinaryPath);
            Assert.Equal(1, legacy.Removes);
            Assert.True(registration.IsEnabled());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void SetEnabled_true_rejects_a_missing_executable_and_leaves_legacy_run_key()
    {
        var services = new FakeServices();
        var legacy = new FakeLegacy();
        var registration = new ServiceStartupRegistration(services, legacy);

        var exception = Assert.Throws<HostOperationException>(() =>
            registration.SetEnabled(true, Path.Combine(Path.GetTempPath(), "missing-betterrdp-service.exe")));

        Assert.False(string.IsNullOrWhiteSpace(exception.Message));
        Assert.Null(services.EnabledName);
        Assert.Equal(0, legacy.Removes);
    }

    [Fact]
    public void SetEnabled_false_disables_and_stops_without_requiring_the_executable()
    {
        var services = new FakeServices { Start = BackgroundServiceStart.Automatic };
        var legacy = new FakeLegacy();
        var registration = new ServiceStartupRegistration(services, legacy);

        registration.SetEnabled(false, "");

        Assert.Equal(BetterRdpBackgroundService.Name, services.DisabledName);
        Assert.Equal(1, legacy.Removes);
        Assert.False(registration.IsEnabled());
    }

    [Fact]
    public void StopUntilNextBoot_stops_without_disabling_or_touching_the_run_key()
    {
        var services = new FakeServices { Start = BackgroundServiceStart.Automatic };
        var legacy = new FakeLegacy();
        var registration = new ServiceStartupRegistration(services, legacy);

        registration.StopUntilNextBoot();

        Assert.Equal(BetterRdpBackgroundService.Name, services.StoppedName);
        Assert.Null(services.DisabledName);
        Assert.Equal(0, legacy.Removes);
        Assert.True(registration.IsEnabled());
    }

    [Fact]
    public void RemoveLegacyUserLoginEntry_only_clears_the_old_run_value()
    {
        var services = new FakeServices();
        var legacy = new FakeLegacy();
        var registration = new ServiceStartupRegistration(services, legacy);

        registration.RemoveLegacyUserLoginEntry();

        Assert.Equal(1, legacy.Removes);
        Assert.Null(services.EnabledName);
        Assert.Null(services.DisabledName);
        Assert.Null(services.StoppedName);
    }

    private sealed class FakeServices : IBackgroundServiceControl
    {
        public BackgroundServiceStart Start { get; set; } = BackgroundServiceStart.Missing;

        public string? EnabledName { get; private set; }

        public string? BinaryPath { get; private set; }

        public string? DisabledName { get; private set; }

        public string? StoppedName { get; private set; }

        public BackgroundServiceStart GetStart(string serviceName) => Start;

        public void EnableAutomatic(string serviceName, string displayName, string description, string binaryPath)
        {
            EnabledName = serviceName;
            BinaryPath = binaryPath;
            Assert.False(string.IsNullOrWhiteSpace(displayName));
            Assert.False(string.IsNullOrWhiteSpace(description));
            Start = BackgroundServiceStart.Automatic;
        }

        public void DisableAndStop(string serviceName)
        {
            DisabledName = serviceName;
            Start = BackgroundServiceStart.Other;
        }

        public void StopLeavingStartMode(string serviceName) => StoppedName = serviceName;
    }

    private sealed class FakeLegacy : ILegacyLoginStartup
    {
        public int Removes { get; private set; }

        public void Remove() => Removes++;
    }
}

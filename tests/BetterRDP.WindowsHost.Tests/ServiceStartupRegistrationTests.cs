using BetterRDP.WindowsHost.Settings;

namespace BetterRDP.WindowsHost.Tests;

public sealed class ServiceStartupRegistrationTests
{
    [Fact]
    public void RemoveLegacyUserLoginEntry_only_clears_the_old_run_value()
    {
        var legacy = new FakeLegacy();
        var registration = new ServiceStartupRegistration(legacy);

        registration.RemoveLegacyUserLoginEntry();

        Assert.Equal(1, legacy.Removes);
    }

    private sealed class FakeLegacy : ILegacyLoginStartup
    {
        public int Removes { get; private set; }

        public void Remove() => Removes++;
    }
}

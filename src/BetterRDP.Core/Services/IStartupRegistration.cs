namespace BetterRDP.Core.Services;

public interface IStartupRegistration
{
    bool IsEnabled();

    void SetEnabled(bool enabled, string executablePath);

    /// <summary>
    /// Stops the background service and leaves its start type unchanged,
    /// so an Automatic service comes back on the next boot.
    /// </summary>
    void StopUntilNextBoot();

    /// <summary>Deletes the per-user Run value used by older builds.</summary>
    void RemoveLegacyUserLoginEntry();
}

namespace BetterRDP.Core.Services;

public interface IStartupRegistration
{
    bool IsEnabled();

    void SetEnabled(bool enabled, string executablePath);
}

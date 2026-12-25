namespace BetterRDP.Core.Services;

public interface IStartupRegistration
{
    /// <summary>Deletes the per-user Run value used by older builds.</summary>
    void RemoveLegacyUserLoginEntry();
}

using BetterRDP.Core.Models;

namespace BetterRDP.Core.Services;

public interface IAppSettingsStore
{
    AppSettings Load();

    void Save(AppSettings settings);
}

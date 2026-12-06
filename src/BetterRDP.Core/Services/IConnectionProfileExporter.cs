using BetterRDP.Core.Models;

namespace BetterRDP.Core.Services;

public interface IConnectionProfileExporter
{
    string BuildRdpFile(ConnectionProfile profile);

    string BuildMstscCommand(ConnectionProfile profile);
}

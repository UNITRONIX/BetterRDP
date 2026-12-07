using BetterRDP.Core.Logging;

namespace BetterRDP.Core.Services;

public interface IAppLog
{
    string DirectoryPath { get; }

    void Write(AppLogLevel level, string source, string message, Exception? exception = null);

    void Info(string source, string message);

    void Warning(string source, string message);

    void Error(string source, string message, Exception? exception = null);

    IReadOnlyList<string> ReadRecentErrors(int maxEntries = 20);
}

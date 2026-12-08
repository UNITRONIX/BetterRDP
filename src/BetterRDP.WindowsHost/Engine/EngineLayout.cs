namespace BetterRDP.WindowsHost.Engine;

public static class EngineLayout
{
    public const string EngineFolderName = "Engine";
    public const string DllFileName = "BetterRDP.SessionEngine.dll";
    public const string IniFileName = "BetterRDP.SessionEngine.ini";
    public const string IntegrityFileName = "engine.integrity.json";
    public const string WindowsStateFileName = "windows-state.json";
    public const string LogFileName = "BetterRDP.SessionEngine.log";
    public const string ApplyFileName = "BetterRDP.SessionEngine.apply";

    public static string ProgramFilesEngineDirectory
        => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "BetterRDP",
            EngineFolderName);

    public static string ProgramFilesDllPath => Path.Combine(ProgramFilesEngineDirectory, DllFileName);

    public static string ProgramFilesIniPath => Path.Combine(ProgramFilesEngineDirectory, IniFileName);

    public static string ProgramFilesStatePath => Path.Combine(ProgramFilesEngineDirectory, WindowsStateFileName);

    public static string PayloadEngineDirectory(string hostAppDirectory)
        => Path.Combine(hostAppDirectory, EngineFolderName);

    public static string PayloadDllPath(string hostAppDirectory)
        => Path.Combine(PayloadEngineDirectory(hostAppDirectory), DllFileName);

    public static string PayloadIniPath(string hostAppDirectory)
        => Path.Combine(PayloadEngineDirectory(hostAppDirectory), IniFileName);

    public static string PayloadIntegrityPath(string hostAppDirectory)
        => Path.Combine(PayloadEngineDirectory(hostAppDirectory), IntegrityFileName);

    public static string ProgramFilesIntegrityPath
        => Path.Combine(ProgramFilesEngineDirectory, IntegrityFileName);

    public static bool IsOurServiceDll(string? serviceDllPath)
    {
        if (string.IsNullOrWhiteSpace(serviceDllPath))
        {
            return false;
        }

        var expanded = Environment.ExpandEnvironmentVariables(serviceDllPath.Trim().Trim('"'));
        var fileName = Path.GetFileName(expanded);
        return string.Equals(fileName, DllFileName, StringComparison.OrdinalIgnoreCase);
    }

    public static string? ResolveIniPathBesideServiceDll(string? serviceDllPath)
    {
        if (!IsOurServiceDll(serviceDllPath))
        {
            return null;
        }

        var expanded = Environment.ExpandEnvironmentVariables(serviceDllPath!.Trim().Trim('"'));
        var directory = Path.GetDirectoryName(expanded);
        if (string.IsNullOrEmpty(directory))
        {
            return null;
        }

        var ini = Path.Combine(directory, IniFileName);
        return File.Exists(ini) ? ini : null;
    }
}

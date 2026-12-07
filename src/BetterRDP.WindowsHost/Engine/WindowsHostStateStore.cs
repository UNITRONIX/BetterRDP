using System.Text.Json;
using BetterRDP.Core;

namespace BetterRDP.WindowsHost.Engine;

public sealed class WindowsHostStateStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _path;

    public WindowsHostStateStore()
        : this(EngineLayout.ProgramFilesStatePath)
    {
    }

    internal WindowsHostStateStore(string path) => _path = path;

    public string Path => _path;

    public WindowsHostStateSnapshot? TryLoad()
    {
        try
        {
            if (!File.Exists(_path))
            {
                return null;
            }

            return JsonSerializer.Deserialize<WindowsHostStateSnapshot>(File.ReadAllText(_path));
        }
        catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void Save(WindowsHostStateSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var directory = System.IO.Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(_path, JsonSerializer.Serialize(snapshot, JsonOptions));
    }

    public void Delete()
    {
        try
        {
            if (File.Exists(_path))
            {
                File.Delete(_path);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new HostOperationException("Nie udało się usunąć zrzutu stanu Windows.", exception);
        }
    }
}

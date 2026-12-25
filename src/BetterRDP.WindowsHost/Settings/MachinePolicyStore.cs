using System.Text;
using System.Text.Json;
using BetterRDP.Core.Policy;
using BetterRDP.Core.Services;
using BetterRDP.WindowsHost.Storage;

namespace BetterRDP.WindowsHost.Settings;

/// <summary>
/// policy.json in ProgramData: the single copy the GUI edits and the service enforces. Writes go
/// through a temporary file plus a same-directory move so an interrupted write cannot leave a
/// half-written policy, and a broken file degrades to safe defaults instead of taking the service
/// down. Values are clamped by PolicyValidator on both read and write, so a hand-edited file cannot
/// smuggle in a policy the UI would never offer.
/// </summary>
public sealed class MachinePolicyStore : IHostPolicyStore
{
    private const string LogSource = "policy.store";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private readonly string _path;
    private readonly IAppLog? _log;

    public MachinePolicyStore(IAppLog? log = null)
        : this(ProgramDataLayout.PolicyPath, log)
    {
    }

    internal MachinePolicyStore(string path, IAppLog? log = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = path;
        _log = log;
    }

    public bool Exists() => File.Exists(_path);

    public HostPolicy Load()
    {
        var policy = TryRead();
        if (policy is null)
        {
            return DefaultPolicy();
        }

        PolicyValidator.Normalize(policy);
        return policy;
    }

    public IReadOnlyList<string> Save(HostPolicy policy, string? actor)
    {
        ArgumentNullException.ThrowIfNull(policy);

        var now = DateTimeOffset.UtcNow;
        var warnings = new List<string>(PolicyValidator.Normalize(policy, now));
        var onDisk = OnDiskRevision();
        if (onDisk > policy.Revision)
        {
            // Two GUIs can be open on one host, and refusing to save would look like a broken button,
            // so the newer edit wins while the revision keeps the overwrite visible in the file.
            _log?.Warning(LogSource, $"policy.save.staleBase disk={onDisk} editor={policy.Revision}");
            warnings.Add(PolicyValidator.KeyConcurrentEdit);
            policy.Revision = onDisk;
        }

        policy.Revision += 1;
        policy.UpdatedAtUtc = now;
        policy.UpdatedBy = string.IsNullOrWhiteSpace(actor) ? Environment.UserName : actor.Trim();

        var temp = $"{_path}.{Environment.ProcessId}.new";
        try
        {
            EnsureLocation();
            File.WriteAllText(temp, JsonSerializer.Serialize(policy, JsonOptions));

            // The service reads this file on every tick; a reader that is a few microseconds late must
            // not turn a save into an error dialog, so one short retry covers the collision window.
            try
            {
                File.Move(temp, _path, overwrite: true);
            }
            catch (IOException)
            {
                Thread.Sleep(200);
                File.Move(temp, _path, overwrite: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _log?.Error(LogSource, "policy.save.failed", exception);
            throw;
        }
        finally
        {
            TryDelete(temp);
        }

        _log?.Info(LogSource, $"policy.saved revision={policy.Revision} by={policy.UpdatedBy}");
        return warnings;
    }

    private void EnsureLocation()
    {
        var directory = Path.GetDirectoryName(_path);
        if (string.IsNullOrEmpty(directory))
        {
            return;
        }

        Directory.CreateDirectory(directory);

        // Access rules are rewritten only for the real shared location; an alternate path, such as a
        // test folder, must not drag ProgramData permissions into it.
        if (string.Equals(directory, ProgramDataLayout.Root, StringComparison.OrdinalIgnoreCase))
        {
            ProgramDataLayout.Ensure();
        }
    }

    /// <summary>
    /// Read with FileShare.ReadWrite: the service loads the policy on every tick and a plain
    /// ReadAllText would deny the GUI's replace for the duration of the read.
    /// </summary>
    private string ReadShared()
    {
        using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static HostPolicy DefaultPolicy()
    {
        var fallback = new HostPolicy();
        PolicyValidator.Normalize(fallback);
        return fallback;
    }

    private HostPolicy? TryRead()
    {
        try
        {
            if (!File.Exists(_path))
            {
                return null;
            }

            return JsonSerializer.Deserialize<HostPolicy>(ReadShared(), JsonOptions);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException)
        {
            _log?.Error(LogSource, "policy.read.failed", exception);
            return null;
        }
    }

    private long OnDiskRevision()
    {
        try
        {
            if (!File.Exists(_path))
            {
                return 0;
            }

            using var document = JsonDocument.Parse(ReadShared());
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (property.Name.Equals("Revision", StringComparison.OrdinalIgnoreCase)
                    && property.Value.TryGetInt64(out var revision)
                    && revision > 0)
                {
                    return revision;
                }
            }
        }
        catch (Exception exception) when (exception is IOException or JsonException
                                         or UnauthorizedAccessException or InvalidOperationException)
        {
            // A policy that cannot be parsed is about to be replaced, so its revision is unknown only.
            _log?.Warning(LogSource, "policy.revision.unknown");
        }

        return 0;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // A leftover temporary file is cleaned up by the next write.
        }
    }
}

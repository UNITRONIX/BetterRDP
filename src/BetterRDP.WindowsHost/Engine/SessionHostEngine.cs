using BetterRDP.Core;
using BetterRDP.Core.Engine;
using BetterRDP.Core.Models;
using BetterRDP.Core.Services;
using BetterRDP.WindowsHost.Rdp;

namespace BetterRDP.WindowsHost.Engine;

public sealed class SessionHostEngine : ISessionHostEngine
{
    private readonly string _payloadRoot;

    public SessionHostEngine()
        : this(AppContext.BaseDirectory)
    {
    }

    internal SessionHostEngine(string payloadRoot)
    {
        _payloadRoot = payloadRoot;
    }

    public Task<EngineStatus> GetStatusAsync(CancellationToken cancellationToken)
        => Task.Run(() => Read(cancellationToken), cancellationToken);

    public Task InstallAsync(CancellationToken cancellationToken)
        => Task.Run(() => Install(cancellationToken), cancellationToken);

    public Task UninstallAsync(CancellationToken cancellationToken)
        => Task.Run(() => Uninstall(cancellationToken), cancellationToken);

    public Task EnableAsync(CancellationToken cancellationToken)
        => Task.Run(() => Enable(cancellationToken), cancellationToken);

    public Task DisableAsync(CancellationToken cancellationToken)
        => Task.Run(() => Disable(cancellationToken), cancellationToken);

    internal static EngineStatus Read(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var termsrvVersion = TermServiceDllConfig.ReadTermsrvFileVersion();
        var serviceDll = TermServiceDllConfig.ReadServiceDll();
        var filesOnDisk = EngineFilesPresent(EngineLayout.ProgramFilesEngineDirectory);

        string? iniPath = null;
        string? iniText = null;
        var linkedDllExists = false;

        if (EngineLayout.IsOurServiceDll(serviceDll))
        {
            var expanded = Environment.ExpandEnvironmentVariables(serviceDll!.Trim().Trim('"'));
            linkedDllExists = File.Exists(expanded);
            iniPath = EngineLayout.ResolveIniPathBesideServiceDll(serviceDll);
        }
        else if (filesOnDisk)
        {
            iniPath = EngineLayout.ProgramFilesIniPath;
        }

        if (iniPath is not null)
        {
            try
            {
                iniText = File.ReadAllText(iniPath);
            }
            catch
            {
                iniText = null;
            }
        }

        return Evaluate(
            serviceDll,
            linkedDllExists,
            filesOnDisk,
            termsrvVersion,
            iniPath,
            iniText,
            TermService.IsRunning());
    }

    /// <summary>Pure status decision used by unit tests.</summary>
    internal static EngineStatus Evaluate(
        string? serviceDll,
        bool linkedEngineDllExists,
        bool engineFilesOnDisk,
        string? termsrvVersion,
        string? iniPath,
        string? iniText,
        bool termServiceRunning)
    {
        var healthParts = new List<string>
        {
            termServiceRunning ? "TermService: OK" : "TermService: zatrzymany",
        };

        if (!EngineLayout.IsOurServiceDll(serviceDll))
        {
            if (!IsDefaultTermsrv(serviceDll) && !string.IsNullOrWhiteSpace(serviceDll))
            {
                healthParts.Add("ServiceDll: obcy wrapper");
                return new EngineStatus(
                    EngineCapability.NotInstalled,
                    "TermService używa innego wrappera — BetterRDP nie przejmuje limitu sesji.",
                    termsrvVersion,
                    EngineHealth.Unhealthy,
                    string.Join(" · ", healthParts),
                    SessionLimitLifted: false);
            }

            healthParts.Add("ServiceDll: termsrv (stock)");
            if (engineFilesOnDisk)
            {
                healthParts.Add("Pliki silnika: zachowane");
                healthParts.Add("Limit sesji: Windows (1)");
                var buildHint = BuildSupportHint(iniText, termsrvVersion);
                if (buildHint is not null)
                {
                    healthParts.Add(buildHint);
                }

                return new EngineStatus(
                    EngineCapability.Disabled,
                    "Silnik wyłączony — TermService ładuje oryginalny termsrv.dll (bezpieczne dla Windows Update). Limit jednej sesji obowiązuje.",
                    termsrvVersion,
                    termServiceRunning ? EngineHealth.Healthy : EngineHealth.Degraded,
                    string.Join(" · ", healthParts),
                    SessionLimitLifted: false);
            }

            healthParts.Add("Pliki silnika: brak");
            healthParts.Add("Limit sesji: Windows (1)");
            return new EngineStatus(
                EngineCapability.NotInstalled,
                "Silnik BetterRDP nie jest zainstalowany. Obowiązuje systemowy limit jednej sesji.",
                termsrvVersion,
                EngineHealth.Unhealthy,
                string.Join(" · ", healthParts),
                SessionLimitLifted: false);
        }

        healthParts.Add("ServiceDll: BetterRDP");
        healthParts.Add("Limit sesji: wyłączony");

        if (!linkedEngineDllExists)
        {
            healthParts.Add("DLL: brak");
            return new EngineStatus(
                EngineCapability.NotInstalled,
                "ServiceDll wskazuje na BetterRDP.SessionEngine.dll, ale plik nie istnieje.",
                termsrvVersion,
                EngineHealth.Unhealthy,
                string.Join(" · ", healthParts),
                SessionLimitLifted: false);
        }

        healthParts.Add("DLL: OK");

        if (string.IsNullOrWhiteSpace(iniPath) || iniText is null)
        {
            healthParts.Add("INI: brak");
            return new EngineStatus(
                EngineCapability.Unsupported,
                "Znaleziono wrapper silnika, ale brak albo nieczytelny plik BetterRDP.SessionEngine.ini obok DLL.",
                termsrvVersion,
                EngineHealth.Degraded,
                string.Join(" · ", healthParts),
                SessionLimitLifted: true);
        }

        healthParts.Add("INI: OK");

        EngineIniCatalog catalog;
        try
        {
            catalog = EngineIniCatalog.Parse(iniText);
        }
        catch (Exception exception)
        {
            healthParts.Add("INI: błąd");
            return new EngineStatus(
                EngineCapability.Unsupported,
                $"Nie udało się odczytać INI silnika: {exception.Message}",
                termsrvVersion,
                EngineHealth.Degraded,
                string.Join(" · ", healthParts),
                SessionLimitLifted: true);
        }

        if (string.IsNullOrWhiteSpace(termsrvVersion))
        {
            healthParts.Add("Build: nieznany");
            return new EngineStatus(
                EngineCapability.Unsupported,
                "Nie udało się odczytać wersji termsrv.dll.",
                termsrvVersion,
                EngineHealth.Degraded,
                string.Join(" · ", healthParts),
                SessionLimitLifted: true);
        }

        if (!catalog.Supports(termsrvVersion))
        {
            healthParts.Add($"Build: brak sekcji {termsrvVersion}");
            return new EngineStatus(
                EngineCapability.Unsupported,
                $"Build nieobsługiwany: termsrv.dll {termsrvVersion} nie ma sekcji w INI silnika. Wyłącz silnik przed Windows Update, uzupełnij INI, potem włącz ponownie.",
                termsrvVersion,
                EngineHealth.Degraded,
                string.Join(" · ", healthParts),
                SessionLimitLifted: true);
        }

        healthParts.Add($"Build: {termsrvVersion}");
        var health = termServiceRunning ? EngineHealth.Healthy : EngineHealth.Degraded;
        return new EngineStatus(
            EngineCapability.Ready,
            termServiceRunning
                ? $"Silnik włączony — limit jednej sesji wyłączony (termsrv {termsrvVersion})."
                : $"Silnik podpięty dla termsrv {termsrvVersion}, ale TermService nie działa.",
            termsrvVersion,
            health,
            string.Join(" · ", healthParts),
            SessionLimitLifted: true);
    }

    private void Install(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EnsureNoForeignWrapper();
        DeployPayload(cancellationToken);
        PointServiceDllAtEngine();
        TermService.Restart();
    }

    private void Uninstall(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var current = TermServiceDllConfig.ReadServiceDll();
        if (!EngineLayout.IsOurServiceDll(current)
            && !IsDefaultTermsrv(current)
            && !string.IsNullOrWhiteSpace(current))
        {
            throw new HostOperationException("ServiceDll nie wskazuje na silnik BetterRDP — odinstalowanie przerwane.");
        }

        if (EngineLayout.IsOurServiceDll(current))
        {
            TermServiceDllConfig.RestoreDefaultTermsrv();
            TermService.Restart();
        }

        TryDeleteEngineFiles();
    }

    private void Enable(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EnsureNoForeignWrapper();

        if (!EngineFilesPresent(EngineLayout.ProgramFilesEngineDirectory))
        {
            throw new HostOperationException(
                "Brak plików silnika w Program Files. Najpierw użyj Zainstaluj.");
        }

        if (!File.Exists(EngineLayout.ProgramFilesDllPath)
            || !File.Exists(EngineLayout.ProgramFilesIniPath))
        {
            throw new HostOperationException("Niekompletna instalacja silnika (DLL/INI). Zainstaluj ponownie.");
        }

        // Refresh INI/DLL from publish payload when available (keeps Enable safe after Host update).
        var payloadDll = EngineLayout.PayloadDllPath(_payloadRoot);
        var payloadIni = EngineLayout.PayloadIniPath(_payloadRoot);
        if (File.Exists(payloadDll) && File.Exists(payloadIni))
        {
            File.Copy(payloadDll, EngineLayout.ProgramFilesDllPath, overwrite: true);
            File.Copy(payloadIni, EngineLayout.ProgramFilesIniPath, overwrite: true);
        }

        PointServiceDllAtEngine();
        TermService.Restart();
    }

    private static void Disable(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var current = TermServiceDllConfig.ReadServiceDll();
        if (!EngineLayout.IsOurServiceDll(current))
        {
            if (IsDefaultTermsrv(current))
            {
                return;
            }

            throw new HostOperationException("ServiceDll nie wskazuje na silnik BetterRDP — wyłączenie przerwane.");
        }

        // Stock termsrv first, then restart — Windows Update can replace termsrv.dll safely.
        TermServiceDllConfig.RestoreDefaultTermsrv();
        TermService.Restart();
    }

    private void DeployPayload(CancellationToken cancellationToken)
    {
        var payloadDll = EngineLayout.PayloadDllPath(_payloadRoot);
        var payloadIni = EngineLayout.PayloadIniPath(_payloadRoot);
        if (!File.Exists(payloadDll))
        {
            throw new HostOperationException(
                $"Brak {EngineLayout.DllFileName} w folderze Engine obok BetterRDP.exe. Zbuduj natywny silnik (native\\BetterRDP.SessionEngine\\build.ps1) i opublikuj ponownie.");
        }

        if (!File.Exists(payloadIni))
        {
            throw new HostOperationException(
                $"Brak {EngineLayout.IniFileName} w folderze Engine obok BetterRDP.exe.");
        }

        var targetDir = EngineLayout.ProgramFilesEngineDirectory;
        Directory.CreateDirectory(targetDir);
        cancellationToken.ThrowIfCancellationRequested();
        File.Copy(payloadDll, EngineLayout.ProgramFilesDllPath, overwrite: true);
        File.Copy(payloadIni, EngineLayout.ProgramFilesIniPath, overwrite: true);
        var noticeSrc = Path.Combine(EngineLayout.PayloadEngineDirectory(_payloadRoot), "NOTICE");
        if (File.Exists(noticeSrc))
        {
            File.Copy(noticeSrc, Path.Combine(targetDir, "NOTICE"), overwrite: true);
        }
    }

    private static void PointServiceDllAtEngine()
        => TermServiceDllConfig.WriteServiceDll(EngineLayout.ProgramFilesDllPath);

    private static void EnsureNoForeignWrapper()
    {
        var current = TermServiceDllConfig.ReadServiceDll();
        if (!string.IsNullOrWhiteSpace(current)
            && !EngineLayout.IsOurServiceDll(current)
            && !IsDefaultTermsrv(current))
        {
            var name = Path.GetFileName(Environment.ExpandEnvironmentVariables(current.Trim().Trim('"')));
            throw new HostOperationException(
                $"TermService używa już innego wrappera ({name}). Odinstaluj go zanim włączysz silnik BetterRDP.");
        }
    }

    private static void TryDeleteEngineFiles()
    {
        try
        {
            var dir = EngineLayout.ProgramFilesEngineDirectory;
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }

            var parent = Path.GetDirectoryName(dir);
            if (parent is not null
                && Directory.Exists(parent)
                && Directory.GetFileSystemEntries(parent).Length == 0)
            {
                Directory.Delete(parent);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Files may stay locked briefly after TermService restart; registry is already restored.
        }
    }

    internal static bool EngineFilesPresent(string engineDirectory)
    {
        var dll = Path.Combine(engineDirectory, EngineLayout.DllFileName);
        var ini = Path.Combine(engineDirectory, EngineLayout.IniFileName);
        return File.Exists(dll) && File.Exists(ini);
    }

    private static string? BuildSupportHint(string? iniText, string? termsrvVersion)
    {
        if (string.IsNullOrWhiteSpace(iniText) || string.IsNullOrWhiteSpace(termsrvVersion))
        {
            return null;
        }

        try
        {
            var catalog = EngineIniCatalog.Parse(iniText);
            return catalog.Supports(termsrvVersion)
                ? $"Build: {termsrvVersion} (OK po włączeniu)"
                : $"Build: brak sekcji {termsrvVersion}";
        }
        catch
        {
            return "INI: błąd";
        }
    }

    private static bool IsDefaultTermsrv(string? serviceDll)
    {
        if (string.IsNullOrWhiteSpace(serviceDll))
        {
            return true;
        }

        var expanded = Environment.ExpandEnvironmentVariables(serviceDll.Trim().Trim('"'));
        var fileName = Path.GetFileName(expanded);
        return string.Equals(fileName, "termsrv.dll", StringComparison.OrdinalIgnoreCase);
    }
}

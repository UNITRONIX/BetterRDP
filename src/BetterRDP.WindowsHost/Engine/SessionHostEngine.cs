using BetterRDP.Core;
using BetterRDP.Core.Engine;
using BetterRDP.Core.Models;
using BetterRDP.Core.Services;
using BetterRDP.WindowsHost.Rdp;

namespace BetterRDP.WindowsHost.Engine;

public sealed class SessionHostEngine : ISessionHostEngine
{
    private readonly string _payloadRoot;
    private readonly WindowsHostStateStore _stateStore;

    public SessionHostEngine()
        : this(AppContext.BaseDirectory, new WindowsHostStateStore())
    {
    }

    internal SessionHostEngine(string payloadRoot, WindowsHostStateStore? stateStore = null)
    {
        _payloadRoot = payloadRoot;
        _stateStore = stateStore ?? new WindowsHostStateStore();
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

    internal EngineStatus Read(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var termsrvVersion = TermServiceDllConfig.ReadTermsrvFileVersion();
        var serviceDll = TermServiceDllConfig.ReadServiceDll();
        var filesOnDisk = EngineFilesPresent(EngineLayout.ProgramFilesEngineDirectory);
        var snapshot = _stateStore.TryLoad();
        var windowsRestored = !EngineLayout.IsOurServiceDll(serviceDll)
            && TermServiceDllConfig.MatchesSnapshot(serviceDll, snapshot ?? WindowsHostStateSnapshot.CreateDefault());
        var collision = TermsrvCollisionScanner.Scan(serviceDll);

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

        var status = Evaluate(
            serviceDll,
            linkedDllExists,
            filesOnDisk,
            termsrvVersion,
            iniPath,
            iniText,
            TermService.IsRunning(),
            windowsRestored,
            collision);

        return AttachIntegrity(status, filesOnDisk);
    }

    private static EngineStatus AttachIntegrity(EngineStatus status, bool filesOnDisk)
    {
        if (!filesOnDisk)
        {
            return status with { Integrity = "Brak plików silnika" };
        }

        try
        {
            var report = EngineHardening.InspectDirectory(EngineLayout.ProgramFilesEngineDirectory);
            var summary = EngineHardening.FormatSummary(report);
            var healthParts = string.IsNullOrWhiteSpace(status.HealthDetail)
                ? summary
                : status.HealthDetail + " · " + summary;

            var health = status.Health;
            if (report.Hash.State is EngineIntegrityState.Mismatch or EngineIntegrityState.Invalid)
            {
                health = EngineHealth.Unhealthy;
            }
            else if (report.Hash.State == EngineIntegrityState.MissingManifest
                     || report.Signature is { Trusted: false })
            {
                if (health == EngineHealth.Healthy)
                {
                    health = EngineHealth.Degraded;
                }
            }

            return status with
            {
                Integrity = summary,
                Health = health,
                HealthDetail = healthParts
            };
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or HostOperationException)
        {
            return status with
            {
                Integrity = "Nie udało się sprawdzić: " + exception.Message,
                Health = status.Health == EngineHealth.Healthy ? EngineHealth.Degraded : status.Health
            };
        }
    }

    /// <summary>Pure status decision used by unit tests.</summary>
    internal static EngineStatus Evaluate(
        string? serviceDll,
        bool linkedEngineDllExists,
        bool engineFilesOnDisk,
        string? termsrvVersion,
        string? iniPath,
        string? iniText,
        bool termServiceRunning,
        bool windowsStateRestored = false,
        EngineCollisionReport? collision = null)
    {
        collision ??= EngineCollisionReport.Empty;
        var healthParts = new List<string>
        {
            termServiceRunning ? "TermService: OK" : "TermService: zatrzymany",
        };

        if (collision.HasBlocking && !EngineLayout.IsOurServiceDll(serviceDll))
        {
            healthParts.Add("Kolizja: blokująca");
            healthParts.AddRange(collision.Findings.Select(f => f.Message));
            return new EngineStatus(
                EngineCapability.Conflicted,
                "Wykryto kolizję z innym wrapperem / patchem termsrv — BetterRDP nie przejmuje limitu sesji. Odinstaluj konflikt przed Instalacją/Włączeniem.",
                termsrvVersion,
                EngineHealth.Unhealthy,
                string.Join(" · ", healthParts),
                SessionLimitLifted: false,
                WindowsStateRestored: false,
                Collision: collision);
        }

        if (!EngineLayout.IsOurServiceDll(serviceDll))
        {
            // Defensive: foreign ServiceDll without scanner finding (should not happen).
            if (!TermServiceDllConfig.IsStockTermsrv(serviceDll) && !string.IsNullOrWhiteSpace(serviceDll))
            {
                var foreign = TermsrvCollisionScanner.ClassifyServiceDll(serviceDll)
                    ?? new EngineCollisionFinding(
                        "foreign-servicedll",
                        $"Obcy ServiceDll: {serviceDll}",
                        EngineCollisionSeverity.Blocking);
                var report = new EngineCollisionReport([foreign]);
                healthParts.Add("ServiceDll: obcy wrapper");
                healthParts.Add("Stan Windows: nieprzywrócony");
                return new EngineStatus(
                    EngineCapability.Conflicted,
                    "TermService używa innego wrappera — BetterRDP nie przejmuje limitu sesji.",
                    termsrvVersion,
                    EngineHealth.Unhealthy,
                    string.Join(" · ", healthParts),
                    SessionLimitLifted: false,
                    WindowsStateRestored: false,
                    Collision: report);
            }

            healthParts.Add("ServiceDll: termsrv (stock)");
            healthParts.Add(windowsStateRestored ? "Stan Windows: przywrócony" : "Stan Windows: stock (bez zrzutu)");
            AppendCollisionHints(healthParts, collision);

            if (engineFilesOnDisk)
            {
                healthParts.Add("Pliki silnika: zachowane");
                healthParts.Add("Limit sesji: Windows (1)");
                var buildHint = BuildSupportHint(iniText, termsrvVersion);
                if (buildHint is not null)
                {
                    healthParts.Add(buildHint);
                }

                var health = ResolveHealth(termServiceRunning, collision, healthyWhenOk: true);
                return new EngineStatus(
                    EngineCapability.Disabled,
                    collision.HasWarningOnly
                        ? "Silnik wyłączony (bezpieczny WU), ale wykryto pozostałości innego wrappera — rozważ ich usunięcie."
                        : "Silnik wyłączony — przywrócono oryginalny ServiceDll (termsrv). Limit jednej sesji obowiązuje; bezpieczne dla Windows Update.",
                    termsrvVersion,
                    health,
                    string.Join(" · ", healthParts),
                    SessionLimitLifted: false,
                    WindowsStateRestored: windowsStateRestored || TermServiceDllConfig.IsStockTermsrv(serviceDll),
                    Collision: collision);
            }

            healthParts.Add("Pliki silnika: brak");
            healthParts.Add("Limit sesji: Windows (1)");
            return new EngineStatus(
                EngineCapability.NotInstalled,
                collision.HasWarningOnly
                    ? "Silnik BetterRDP nie jest zainstalowany. Wykryto pozostałości innego wrappera — odinstaluj je przed instalacją BetterRDP."
                    : "Silnik BetterRDP nie jest zainstalowany. Obowiązuje systemowy limit jednej sesji.",
                termsrvVersion,
                collision.HasWarningOnly ? EngineHealth.Degraded : EngineHealth.Unhealthy,
                string.Join(" · ", healthParts),
                SessionLimitLifted: false,
                WindowsStateRestored: true,
                Collision: collision);
        }

        healthParts.Add("ServiceDll: BetterRDP");
        healthParts.Add("Limit sesji: wyłączony");
        healthParts.Add("Stan Windows: zmodyfikowany");
        AppendCollisionHints(healthParts, collision);

        if (!linkedEngineDllExists)
        {
            healthParts.Add("DLL: brak");
            return new EngineStatus(
                EngineCapability.NotInstalled,
                "ServiceDll wskazuje na BetterRDP.SessionEngine.dll, ale plik nie istnieje.",
                termsrvVersion,
                EngineHealth.Unhealthy,
                string.Join(" · ", healthParts),
                SessionLimitLifted: false,
                WindowsStateRestored: false,
                Collision: collision);
        }

        healthParts.Add("DLL: OK");

        if (string.IsNullOrWhiteSpace(iniPath) || iniText is null)
        {
            healthParts.Add("INI: brak");
            return new EngineStatus(
                EngineCapability.Unsupported,
                "Znaleziono wrapper silnika, ale brak albo nieczytelny plik BetterRDP.SessionEngine.ini obok DLL.",
                termsrvVersion,
                ResolveHealth(termServiceRunning, collision, healthyWhenOk: false),
                string.Join(" · ", healthParts),
                SessionLimitLifted: true,
                WindowsStateRestored: false,
                Collision: collision);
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
                ResolveHealth(termServiceRunning, collision, healthyWhenOk: false),
                string.Join(" · ", healthParts),
                SessionLimitLifted: true,
                WindowsStateRestored: false,
                Collision: collision);
        }

        if (string.IsNullOrWhiteSpace(termsrvVersion))
        {
            healthParts.Add("Build: nieznany");
            return new EngineStatus(
                EngineCapability.Unsupported,
                "Nie udało się odczytać wersji termsrv.dll.",
                termsrvVersion,
                ResolveHealth(termServiceRunning, collision, healthyWhenOk: false),
                string.Join(" · ", healthParts),
                SessionLimitLifted: true,
                WindowsStateRestored: false,
                Collision: collision);
        }

        if (!catalog.Supports(termsrvVersion))
        {
            healthParts.Add($"Build: brak sekcji {termsrvVersion}");
            return new EngineStatus(
                EngineCapability.Unsupported,
                $"Build nieobsługiwany: termsrv.dll {termsrvVersion} nie ma sekcji w INI silnika. Wyłącz silnik przed Windows Update, uzupełnij INI, potem włącz ponownie.",
                termsrvVersion,
                ResolveHealth(termServiceRunning, collision, healthyWhenOk: false),
                string.Join(" · ", healthParts),
                SessionLimitLifted: true,
                WindowsStateRestored: false,
                Collision: collision);
        }

        healthParts.Add($"Build: {termsrvVersion}");
        return new EngineStatus(
            EngineCapability.Ready,
            termServiceRunning
                ? collision.HasWarningOnly
                    ? $"Silnik włączony (termsrv {termsrvVersion}), ale wykryto pozostałości innego wrappera."
                    : $"Silnik włączony — limit jednej sesji wyłączony (termsrv {termsrvVersion})."
                : $"Silnik podpięty dla termsrv {termsrvVersion}, ale TermService nie działa.",
            termsrvVersion,
            ResolveHealth(termServiceRunning, collision, healthyWhenOk: true),
            string.Join(" · ", healthParts),
            SessionLimitLifted: true,
            WindowsStateRestored: false,
            Collision: collision);
    }

    private void Install(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EnsureNoCollisions(blockingOnly: true);
        EngineHardening.EnsureSafeToDeploy(EngineLayout.PayloadEngineDirectory(_payloadRoot));
        DeployPayload(cancellationToken);
        CaptureOriginalWindowsStateIfNeeded();
        PointServiceDllAtEngine();
        TermService.Restart();
        VerifyEngineLinked();
    }

    private void Uninstall(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var current = TermServiceDllConfig.ReadServiceDll();
        if (!EngineLayout.IsOurServiceDll(current)
            && !TermServiceDllConfig.IsStockTermsrv(current)
            && !string.IsNullOrWhiteSpace(current))
        {
            throw new HostOperationException("ServiceDll nie wskazuje na silnik BetterRDP — odinstalowanie przerwane.");
        }

        if (EngineLayout.IsOurServiceDll(current) || !TermServiceDllConfig.IsStockTermsrv(current))
        {
            RestoreOriginalWindowsStateAndVerify();
        }
        else if (!TermService.IsRunning())
        {
            TermService.Restart();
            VerifyWindowsRestored();
        }

        TryDeleteEngineFiles();
    }

    private void Enable(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EnsureNoCollisions(blockingOnly: true);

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

        var payloadDir = EngineLayout.PayloadEngineDirectory(_payloadRoot);
        var payloadDll = EngineLayout.PayloadDllPath(_payloadRoot);
        var payloadIni = EngineLayout.PayloadIniPath(_payloadRoot);
        if (File.Exists(payloadDll) && File.Exists(payloadIni))
        {
            EngineHardening.EnsureSafeToDeploy(payloadDir);
            DiskPatchGuard.EnsureNotTermsrvOnDisk(EngineLayout.ProgramFilesDllPath, "enable-refresh");
            RefreshProgramFilesFromPayload(payloadDir, payloadDll, payloadIni);
        }
        else
        {
            // Re-enable existing Program Files install — still refuse tampered payloads.
            EngineHardening.EnsureSafeToDeploy(EngineLayout.ProgramFilesEngineDirectory);
        }

        CaptureOriginalWindowsStateIfNeeded();
        PointServiceDllAtEngine();
        TermService.Restart();
        VerifyEngineLinked();
    }

    private void Disable(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var current = TermServiceDllConfig.ReadServiceDll();
        if (!EngineLayout.IsOurServiceDll(current))
        {
            if (TermServiceDllConfig.IsStockTermsrv(current))
            {
                // Already stock — still verify TermService and refresh snapshot match.
                if (!TermService.IsRunning())
                {
                    TermService.Restart();
                }

                VerifyWindowsRestored();
                return;
            }

            throw new HostOperationException("ServiceDll nie wskazuje na silnik BetterRDP — wyłączenie przerwane.");
        }

        RestoreOriginalWindowsStateAndVerify();
    }

    private void CaptureOriginalWindowsStateIfNeeded()
    {
        var current = TermServiceDllConfig.ReadServiceDll();
        if (EngineLayout.IsOurServiceDll(current))
        {
            // Already on engine — keep existing snapshot if any.
            if (_stateStore.TryLoad() is not null)
            {
                return;
            }

            // Missing snapshot while already linked: synthesize stock default for later restore.
            _stateStore.Save(WindowsHostStateSnapshot.CreateDefault());
            return;
        }

        // First time leaving stock Windows: remember exact ServiceDll (+ kind).
        if (_stateStore.TryLoad() is null)
        {
            _stateStore.Save(TermServiceDllConfig.CaptureCurrent());
        }
    }

    private void RestoreOriginalWindowsStateAndVerify()
    {
        var snapshot = _stateStore.TryLoad() ?? WindowsHostStateSnapshot.CreateDefault();
        TermServiceDllConfig.RestoreFromSnapshot(snapshot);
        TermService.Restart();
        VerifyWindowsRestored(snapshot);
    }

    private void VerifyWindowsRestored(WindowsHostStateSnapshot? snapshot = null)
    {
        snapshot ??= _stateStore.TryLoad() ?? WindowsHostStateSnapshot.CreateDefault();
        var current = TermServiceDllConfig.ReadServiceDll();
        if (!TermServiceDllConfig.MatchesSnapshot(current, snapshot))
        {
            throw new HostOperationException(
                $"Przywracanie nie powiodło się: ServiceDll to „{current}”, oczekiwano „{snapshot.ServiceDll}”.");
        }

        if (EngineLayout.IsOurServiceDll(current))
        {
            throw new HostOperationException("Przywracanie nie powiodło się: ServiceDll nadal wskazuje na silnik BetterRDP.");
        }

        if (!TermService.IsRunning())
        {
            throw new HostOperationException("Przywrócono ServiceDll, ale TermService nie działa.");
        }
    }

    private static void VerifyEngineLinked()
    {
        var current = TermServiceDllConfig.ReadServiceDll();
        if (!EngineLayout.IsOurServiceDll(current))
        {
            throw new HostOperationException(
                $"ServiceDll nie wskazuje na silnik BetterRDP po instalacji (jest: {current}).");
        }

        if (!TermService.IsRunning())
        {
            throw new HostOperationException("Silnik podpięty, ale TermService nie działa.");
        }
    }

    private void DeployPayload(CancellationToken cancellationToken)
    {
        var payloadDir = EngineLayout.PayloadEngineDirectory(_payloadRoot);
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

        DiskPatchGuard.EnsureNotTermsrvOnDisk(payloadDll, "deploy");
        DiskPatchGuard.EnsureNotTermsrvOnDisk(EngineLayout.ProgramFilesDllPath, "deploy");
        DiskPatchGuard.EnsureNotTermsrvOnDisk(EngineLayout.ProgramFilesIniPath, "deploy");

        cancellationToken.ThrowIfCancellationRequested();
        RefreshProgramFilesFromPayload(payloadDir, payloadDll, payloadIni);
        var targetDir = EngineLayout.ProgramFilesEngineDirectory;
        var noticeSrc = Path.Combine(payloadDir, "NOTICE");
        if (File.Exists(noticeSrc))
        {
            EngineFileReplace.CopyIfChanged(
                noticeSrc,
                Path.Combine(targetDir, "NOTICE"),
                TermService.StopForFileReplace);
        }
    }

    private static void RefreshProgramFilesFromPayload(string payloadDir, string payloadDll, string payloadIni)
    {
        var targetDir = EngineLayout.ProgramFilesEngineDirectory;
        Directory.CreateDirectory(targetDir);
        EngineFileReplace.CopyIfChanged(
            payloadDll,
            EngineLayout.ProgramFilesDllPath,
            TermService.StopForFileReplace);
        EngineFileReplace.CopyIfChanged(
            payloadIni,
            EngineLayout.ProgramFilesIniPath,
            TermService.StopForFileReplace);
        CopyIntegrityManifest(payloadDir, targetDir);
    }

    private static void CopyIntegrityManifest(string sourceDir, string targetDir)
    {
        var src = Path.Combine(sourceDir, EngineLayout.IntegrityFileName);
        if (!File.Exists(src))
        {
            return;
        }

        Directory.CreateDirectory(targetDir);
        EngineFileReplace.CopyIfChanged(
            src,
            Path.Combine(targetDir, EngineLayout.IntegrityFileName),
            TermService.StopForFileReplace);
    }

    private static void PointServiceDllAtEngine()
        => TermServiceDllConfig.WriteServiceDll(EngineLayout.ProgramFilesDllPath);

    private static void EnsureNoCollisions(bool blockingOnly)
    {
        var report = TermsrvCollisionScanner.Scan();
        if (blockingOnly ? report.HasBlocking : report.HasAny)
        {
            throw new HostOperationException(
                "Kolizja z innym patchiem / RDP wrapperem: " + report.Summary
                + " Odinstaluj konflikt, potem spróbuj ponownie.");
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

    private static void AppendCollisionHints(List<string> healthParts, EngineCollisionReport collision)
    {
        if (!collision.HasAny)
        {
            healthParts.Add("Kolizje: brak");
            return;
        }

        healthParts.Add(collision.HasBlocking ? "Kolizja: blokująca" : "Kolizja: ostrzeżenie");
        foreach (var finding in collision.Findings.Take(3))
        {
            healthParts.Add(finding.Message);
        }
    }

    private static EngineHealth ResolveHealth(bool termServiceRunning, EngineCollisionReport collision, bool healthyWhenOk)
    {
        if (!termServiceRunning)
        {
            return EngineHealth.Degraded;
        }

        if (collision.HasBlocking)
        {
            return EngineHealth.Unhealthy;
        }

        if (collision.HasWarningOnly)
        {
            return EngineHealth.Degraded;
        }

        return healthyWhenOk ? EngineHealth.Healthy : EngineHealth.Degraded;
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
}

using System.Diagnostics;
using BetterRDP.Core;
using BetterRDP.Core.Engine;
using BetterRDP.Core.Models;
using BetterRDP.Core.Services;
using BetterRDP.WindowsHost.Rdp;
using BetterRDP.WindowsHost.Storage;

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

    public Task UpdateAsync(CancellationToken cancellationToken)
        => Task.Run(() => Update(cancellationToken), cancellationToken);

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

        var patchesApplied = false;
        string? applyFailureReason = null;
        if (EngineLayout.IsOurServiceDll(serviceDll) && iniPath is not null)
        {
            var directory = Path.GetDirectoryName(iniPath);
            if (!string.IsNullOrEmpty(directory))
            {
                var report = ReadApplyReport(
                    Path.Combine(directory, EngineLayout.ApplyFileName),
                    ProgramDataLayout.SessionEngineApplyPath);
                patchesApplied = report.Applied;
                applyFailureReason = report.Reason;
            }
        }

        TryEnsureEngineDirectoryAcls(filesOnDisk);

        var status = Evaluate(
            serviceDll,
            linkedDllExists,
            filesOnDisk,
            termsrvVersion,
            iniPath,
            iniText,
            TermService.IsRunning(),
            windowsRestored,
            collision,
            patchesApplied,
            applyFailureReason);

        status = AttachIntegrity(status, filesOnDisk);
        return AttachVersions(status, filesOnDisk);
    }

    private static EngineStatus AttachIntegrity(EngineStatus status, bool filesOnDisk)
    {
        if (!filesOnDisk)
        {
            return status with { Integrity = L.Get("engine.files.none") };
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
                Integrity = L.Format("engine.integrity.checkfailed", ("detail", exception.Message)),
                Health = status.Health == EngineHealth.Healthy ? EngineHealth.Degraded : status.Health
            };
        }
    }

    private EngineStatus AttachVersions(EngineStatus status, bool filesOnDisk)
    {
        var installedVersion = filesOnDisk
            ? ReadDllVersion(EngineLayout.ProgramFilesDllPath)
                ?? TryReadManifestVersion(EngineLayout.ProgramFilesIntegrityPath)
            : null;
        var payloadDll = EngineLayout.PayloadDllPath(_payloadRoot);
        var payloadVersion = ReadDllVersion(payloadDll)
            ?? TryReadManifestVersion(EngineLayout.PayloadIntegrityPath(_payloadRoot));
        var updateState = EngineUpdateEvaluator.Evaluate(installedVersion, payloadVersion, filesOnDisk);

        return status with
        {
            EngineVersion = installedVersion,
            PayloadVersion = payloadVersion,
            UpdateState = updateState
        };
    }

    internal static bool PathsEqual(string left, string right)
    {
        try
        {
            return string.Equals(
                Path.GetFullPath(left).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                Path.GetFullPath(right).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static string? ReadDllVersion(string path)
    {        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            var raw = info.FileVersion ?? info.ProductVersion;
            return NormalizeVersion(raw);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? TryReadManifestVersion(string path)
    {
        var manifest = EngineIntegrityManifest.TryLoadFile(path);
        return NormalizeVersion(manifest?.EngineVersion);
    }

    private static string? NormalizeVersion(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var trimmed = raw.Trim();
        // FileVersion resources are often "1.0.0.0" — show SemVer-style when the fourth part is 0.
        var parts = trimmed.Split('.');
        if (parts.Length == 4 && parts[3] == "0")
        {
            return string.Join('.', parts[0], parts[1], parts[2]);
        }

        return trimmed;
    }

    private void Update(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var payloadDir = EngineLayout.PayloadEngineDirectory(_payloadRoot);
        var payloadDll = EngineLayout.PayloadDllPath(_payloadRoot);
        var payloadIni = EngineLayout.PayloadIniPath(_payloadRoot);
        if (!File.Exists(payloadDll) || !File.Exists(payloadIni))
        {
            throw new HostOperationException(L.Get("engine.update.missingpayload"));
        }

        if (!EngineFilesPresent(EngineLayout.ProgramFilesEngineDirectory)
            && !PathsEqual(payloadDir, EngineLayout.ProgramFilesEngineDirectory))
        {
            throw new HostOperationException(L.Get("engine.update.notinstalled"));
        }

        EngineHardening.EnsureSafeToDeploy(payloadDir);
        DiskPatchGuard.EnsureNotTermsrvOnDisk(EngineLayout.ProgramFilesDllPath, "update");

        var wasLinked = EngineLayout.IsOurServiceDll(TermServiceDllConfig.ReadServiceDll());
        try
        {
            RefreshProgramFilesFromPayload(payloadDir, payloadDll, payloadIni);
            ApplyEngineAcls();
        }
        catch (Exception exception)
        {
            RestoreStockAndEnsureRunning(exception);
            throw;
        }

        if (wasLinked)
        {
            LinkEngineAndVerifyOrRollback();
        }
        else if (!TermService.IsRunning())
        {
            TermService.Restart();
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
        EngineCollisionReport? collision = null,
        bool patchesApplied = false,
        string? applyFailureReason = null)
    {
        collision ??= EngineCollisionReport.Empty;
        var healthParts = new List<string>
        {
            termServiceRunning ? L.Get("engine.health.termservice.ok") : L.Get("engine.health.termservice.stopped"),
        };

        if (collision.HasBlocking && !EngineLayout.IsOurServiceDll(serviceDll))
        {
            healthParts.Add(L.Get("engine.health.collision.blocking"));
            healthParts.AddRange(collision.Findings.Select(f => f.Message));
            return new EngineStatus(
                EngineCapability.Conflicted,
                L.Get("engine.status.conflict.blocking"),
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
                        L.Format("engine.finding.foreignplain", ("path", serviceDll)),
                        EngineCollisionSeverity.Blocking);
                var report = new EngineCollisionReport([foreign]);
                healthParts.Add(L.Get("engine.health.servicedll.foreign"));
                healthParts.Add(L.Get("engine.health.windows.notrestored"));
                return new EngineStatus(
                    EngineCapability.Conflicted,
                    L.Get("engine.status.conflict.foreign"),
                    termsrvVersion,
                    EngineHealth.Unhealthy,
                    string.Join(" · ", healthParts),
                    SessionLimitLifted: false,
                    WindowsStateRestored: false,
                    Collision: report);
            }

            healthParts.Add(L.Get("engine.health.servicedll.stock"));
            healthParts.Add(windowsStateRestored
                ? L.Get("engine.health.windows.restored")
                : L.Get("engine.health.windows.stock"));
            AppendCollisionHints(healthParts, collision);

            if (engineFilesOnDisk)
            {
                healthParts.Add(L.Get("engine.health.files.kept"));
                healthParts.Add(L.Get("engine.health.limit.windows"));
                var buildHint = BuildSupportHint(iniText, termsrvVersion);
                if (buildHint is not null)
                {
                    healthParts.Add(buildHint);
                }

                var health = ResolveHealth(termServiceRunning, collision, healthyWhenOk: true);
                return new EngineStatus(
                    EngineCapability.Disabled,
                    collision.HasWarningOnly
                        ? L.Get("engine.status.disabled.leftover")
                        : L.Get("engine.status.disabled.restored"),
                    termsrvVersion,
                    health,
                    string.Join(" · ", healthParts),
                    SessionLimitLifted: false,
                    WindowsStateRestored: windowsStateRestored || TermServiceDllConfig.IsStockTermsrv(serviceDll),
                    Collision: collision);
            }

            healthParts.Add(L.Get("engine.health.files.absent"));
            healthParts.Add(L.Get("engine.health.limit.windows"));
            return new EngineStatus(
                EngineCapability.NotInstalled,
                collision.HasWarningOnly
                    ? L.Get("engine.status.notinstalled.leftover")
                    : L.Get("engine.status.notinstalled"),
                termsrvVersion,
                collision.HasWarningOnly ? EngineHealth.Degraded : EngineHealth.Unhealthy,
                string.Join(" · ", healthParts),
                SessionLimitLifted: false,
                WindowsStateRestored: true,
                Collision: collision);
        }

        healthParts.Add(L.Get("engine.health.servicedll.betterrdp"));
        healthParts.Add(patchesApplied
            ? L.Get("engine.health.limit.lifted")
            : L.Get("engine.health.limit.windows"));
        healthParts.Add(L.Get("engine.health.windows.modified"));
        AppendCollisionHints(healthParts, collision);

        if (!linkedEngineDllExists)
        {
            healthParts.Add(L.Get("engine.health.dll.missing"));
            return new EngineStatus(
                EngineCapability.NotInstalled,
                L.Get("engine.status.dllmissing"),
                termsrvVersion,
                EngineHealth.Unhealthy,
                string.Join(" · ", healthParts),
                SessionLimitLifted: false,
                WindowsStateRestored: false,
                Collision: collision);
        }

        healthParts.Add(L.Get("engine.health.dll.ok"));

        if (string.IsNullOrWhiteSpace(iniPath) || iniText is null)
        {
            healthParts.Add(L.Get("engine.health.ini.missing"));
            return new EngineStatus(
                EngineCapability.Unsupported,
                L.Get("engine.status.ini.missing"),
                termsrvVersion,
                ResolveHealth(termServiceRunning, collision, healthyWhenOk: false),
                string.Join(" · ", healthParts),
                SessionLimitLifted: false,
                WindowsStateRestored: false,
                Collision: collision);
        }

        healthParts.Add(L.Get("engine.health.ini.ok"));

        EngineIniCatalog catalog;
        try
        {
            catalog = EngineIniCatalog.Parse(iniText);
        }
        catch (Exception exception)
        {
            healthParts.Add(L.Get("engine.health.ini.error"));
            return new EngineStatus(
                EngineCapability.Unsupported,
                L.Format("engine.status.ini.readfailed", ("detail", exception.Message)),
                termsrvVersion,
                ResolveHealth(termServiceRunning, collision, healthyWhenOk: false),
                string.Join(" · ", healthParts),
                SessionLimitLifted: false,
                WindowsStateRestored: false,
                Collision: collision);
        }

        if (string.IsNullOrWhiteSpace(termsrvVersion))
        {
            healthParts.Add(L.Get("engine.health.build.unknown"));
            return new EngineStatus(
                EngineCapability.Unsupported,
                L.Get("engine.status.termsrv.version"),
                termsrvVersion,
                ResolveHealth(termServiceRunning, collision, healthyWhenOk: false),
                string.Join(" · ", healthParts),
                SessionLimitLifted: false,
                WindowsStateRestored: false,
                Collision: collision);
        }

        if (!patchesApplied)
        {
            var covered = catalog.Supports(termsrvVersion);
            healthParts.Add(covered
                ? L.Format("engine.health.build.notapplied", ("version", termsrvVersion))
                : L.Format("engine.health.build.nosection", ("version", termsrvVersion)));
            if (!string.IsNullOrWhiteSpace(applyFailureReason))
            {
                healthParts.Add(L.Format("engine.health.build.reason", ("reason", applyFailureReason)));
            }

            return new EngineStatus(
                EngineCapability.Unsupported,
                covered
                    ? L.Format("engine.status.unsupported.memory", ("version", termsrvVersion))
                    : L.Format("engine.status.unsupported.section", ("version", termsrvVersion)),
                termsrvVersion,
                ResolveHealth(termServiceRunning, collision, healthyWhenOk: false),
                string.Join(" · ", healthParts),
                SessionLimitLifted: false,
                WindowsStateRestored: false,
                Collision: collision,
                ReasonCode: covered ? "patch-not-in-memory" : "missing-ini-section");
        }

        healthParts.Add(L.Format("engine.health.build.version", ("version", termsrvVersion)));
        return new EngineStatus(
            EngineCapability.Ready,
            termServiceRunning
                ? collision.HasWarningOnly
                    ? L.Format("engine.status.ready.leftover", ("version", termsrvVersion))
                    : L.Format("engine.status.ready", ("version", termsrvVersion))
                : L.Format("engine.status.ready.stopped", ("version", termsrvVersion)),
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
        PrepareWindowsForInstall();
        var payloadDir = EngineLayout.PayloadEngineDirectory(_payloadRoot);
        EngineHardening.EnsureSafeToDeploy(payloadDir);
        ApplyEngineAcls();

        var sameDirectory = PathsEqual(payloadDir, EngineLayout.ProgramFilesEngineDirectory);
        if (!sameDirectory)
        {
            try
            {
                WipeInstalledEnginePayloadKeepingStockSnapshot();
                DeployPayload(cancellationToken);
            }
            catch (Exception exception)
            {
                RestoreStockAndEnsureRunning(exception);
                throw;
            }
        }

        CaptureOriginalWindowsStateIfNeeded();
        LinkEngineAndVerifyOrRollback();
    }

    private void Uninstall(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var current = TermServiceDllConfig.ReadServiceDll();
        if (!EngineLayout.IsOurServiceDll(current)
            && !TermServiceDllConfig.IsStockTermsrv(current)
            && !string.IsNullOrWhiteSpace(current))
        {
            throw new HostOperationException(
                L.Get("engine.uninstall.foreign"),
                HostErrorCodes.EngineUninstall);
        }

        if (EngineLayout.IsOurServiceDll(current))
        {
            RestoreStockWindowsAndVerify();
        }
        else if (!TermService.IsRunning())
        {
            TermService.Restart();
            VerifyStockWindows();
        }

        TryDeleteEngineFiles();
    }

    private void Enable(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        PrepareWindowsForInstall();

        if (!EngineFilesPresent(EngineLayout.ProgramFilesEngineDirectory))
        {
            throw new HostOperationException(L.Get("engine.enable.missingfiles"));
        }

        if (!File.Exists(EngineLayout.ProgramFilesDllPath)
            || !File.Exists(EngineLayout.ProgramFilesIniPath))
        {
            throw new HostOperationException(L.Get("engine.enable.incomplete"));
        }

        var payloadDir = EngineLayout.PayloadEngineDirectory(_payloadRoot);
        var payloadDll = EngineLayout.PayloadDllPath(_payloadRoot);
        var payloadIni = EngineLayout.PayloadIniPath(_payloadRoot);
        try
        {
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
        }
        catch (Exception exception)
        {
            RestoreStockAndEnsureRunning(exception);
            throw;
        }

        ApplyEngineAcls();
        CaptureOriginalWindowsStateIfNeeded();
        LinkEngineAndVerifyOrRollback();
    }

    private void LinkEngineAndVerifyOrRollback()
    {
        try
        {
            ApplyEngineAcls();
            PointServiceDllAtEngine();
            TermService.Restart();
            VerifyEngineLinked();
        }
        catch (Exception exception)
        {
            RestoreStockAndEnsureRunning(exception);
            if (exception is IOException or UnauthorizedAccessException)
            {
                throw;
            }

            throw new HostOperationException(
                L.Format("engine.link.startfailed", ("detail", exception.Message)),
                exception);
        }
    }

    private static void ApplyEngineAcls()
    {
        EngineDirectoryAcl.Apply(EngineLayout.ProgramFilesEngineDirectory);
        EngineDirectoryAcl.Apply(ProgramDataLayout.SessionEngineDirectory);
    }

    private static void TryEnsureEngineDirectoryAcls(bool filesOnDisk)
    {
        if (!filesOnDisk)
        {
            return;
        }

        try
        {
            if (!EngineDirectoryAcl.IsApplied(EngineLayout.ProgramFilesEngineDirectory)
                || !EngineDirectoryAcl.IsApplied(ProgramDataLayout.SessionEngineDirectory))
            {
                ApplyEngineAcls();
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Status refresh stays read-only when ACL repair is not permitted; Enable surfaces the failure.
        }
    }

    private static void RestoreStockAndEnsureRunning(Exception failure)
    {
        try
        {
            TermServiceDllConfig.RestoreDefaultTermsrv();
            TermService.Restart();
        }
        catch (Exception restoreException)
        {
            throw new HostOperationException(
                L.Format(
                    "engine.link.restorefailed",
                    ("expected", TermServiceDllConfig.DefaultTermsrvPath),
                    ("detail", failure.Message + " · " + restoreException.Message)),
                failure);
        }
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

            throw new HostOperationException(L.Get("engine.disable.notours"));
        }

        RestoreOriginalWindowsStateAndVerify();
    }

    private void PrepareWindowsForInstall()
    {
        var report = TermsrvCollisionScanner.Scan();
        ThrowIfTermsrvUnsafe(report);

        if (report.Findings.Any(f =>
                f.Severity == EngineCollisionSeverity.Blocking
                && string.Equals(f.Code, "foreign-servicedll", StringComparison.Ordinal)))
        {
            TermService.StopForFileReplace();
            TermServiceDllConfig.RestoreDefaultTermsrv();
            TermService.EnsureRunning();
            var current = TermServiceDllConfig.ReadServiceDll();
            if (!TermServiceDllConfig.IsStockTermsrv(current))
            {
                throw new HostOperationException(
                    L.Format("engine.prepare.stockfailed", ("current", current)));
            }
        }

        ForeignWrapperCleanup.TryRemoveWarningLeftovers(TermsrvCollisionScanner.Scan());

        report = TermsrvCollisionScanner.Scan();
        ThrowIfTermsrvUnsafe(report);
        if (report.HasBlocking)
        {
            throw new HostOperationException(
                L.Format("engine.prepare.collision", ("detail", report.Summary)));
        }
    }

    private static void ThrowIfTermsrvUnsafe(EngineCollisionReport report)
    {
        var unsafeTermsrv = report.Findings.Any(f =>
            f.Code is "termsrv-missing" or "termsrv-untrusted" or "termsrv-backup");
        if (!unsafeTermsrv)
        {
            return;
        }

        throw new HostOperationException(
            L.Format("engine.prepare.unsafe", ("detail", report.Summary)),
            HostErrorCodes.EnginePayload);
    }

    private void WipeInstalledEnginePayloadKeepingStockSnapshot()
    {
        var dir = EngineLayout.ProgramFilesEngineDirectory;
        if (!Directory.Exists(dir))
        {
            return;
        }

        var current = TermServiceDllConfig.ReadServiceDll();
        if (EngineLayout.IsOurServiceDll(current))
        {
            TermService.StopForFileReplace();
        }

        var snapshot = _stateStore.TryLoad();
        var keepState = snapshot is not null && TermServiceDllConfig.IsStockTermsrv(snapshot.ServiceDll);
        foreach (var name in new[]
                 {
                     EngineLayout.DllFileName,
                     EngineLayout.IniFileName,
                     EngineLayout.IntegrityFileName,
                     "NOTICE"
                 })
        {
            var path = Path.Combine(dir, name);
            if (!File.Exists(path))
            {
                continue;
            }

            DiskPatchGuard.EnsureNotTermsrvOnDisk(path, "wipe");
            File.Delete(path);
        }

        if (!keepState)
        {
            try
            {
                _stateStore.Delete();
            }
            catch (HostOperationException)
            {
                // Missing or locked snapshot must not block a fresh deploy.
            }
        }
    }

    private void CaptureOriginalWindowsStateIfNeeded()
    {
        var existing = _stateStore.TryLoad();
        if (existing is not null && !TermServiceDllConfig.IsStockTermsrv(existing.ServiceDll))
        {
            _stateStore.Delete();
            existing = null;
        }

        if (existing is not null)
        {
            return;
        }

        var current = TermServiceDllConfig.ReadServiceDll();
        _stateStore.Save(TermServiceDllConfig.IsStockTermsrv(current)
            ? TermServiceDllConfig.CaptureCurrent()
            : WindowsHostStateSnapshot.CreateDefault());
    }

    private void RestoreStockWindowsAndVerify()
    {
        TermServiceDllConfig.RestoreDefaultTermsrv();
        TermService.Restart();
        VerifyStockWindows();
    }

    private void RestoreOriginalWindowsStateAndVerify()
    {
        var snapshot = _stateStore.TryLoad();
        if (snapshot is null || !TermServiceDllConfig.IsStockTermsrv(snapshot.ServiceDll))
        {
            snapshot = WindowsHostStateSnapshot.CreateDefault();
        }

        TermServiceDllConfig.RestoreFromSnapshot(snapshot);
        TermService.Restart();
        VerifyWindowsRestored(snapshot);
    }

    private static void VerifyStockWindows()
    {
        var current = TermServiceDllConfig.ReadServiceDll();
        if (!TermServiceDllConfig.IsStockTermsrv(current) || EngineLayout.IsOurServiceDll(current))
        {
            throw new HostOperationException(
                L.Format("engine.verify.stockmismatch", ("current", current)));
        }

        if (!TermService.IsRunning())
        {
            throw new HostOperationException(L.Get("engine.verify.stockstopped"));
        }
    }

    private void VerifyWindowsRestored(WindowsHostStateSnapshot? snapshot = null)
    {
        snapshot ??= _stateStore.TryLoad() ?? WindowsHostStateSnapshot.CreateDefault();
        var current = TermServiceDllConfig.ReadServiceDll();
        if (!TermServiceDllConfig.MatchesSnapshot(current, snapshot))
        {
            throw new HostOperationException(
                L.Format(
                    "engine.verify.snapshotmismatch",
                    ("current", current),
                    ("expected", snapshot.ServiceDll)));
        }

        if (EngineLayout.IsOurServiceDll(current))
        {
            throw new HostOperationException(L.Get("engine.verify.stillours"));
        }

        if (!TermService.IsRunning())
        {
            throw new HostOperationException(L.Get("engine.verify.restoredstopped"));
        }
    }

    private static void VerifyEngineLinked()
    {
        var current = TermServiceDllConfig.ReadServiceDll();
        if (!EngineLayout.IsOurServiceDll(current))
        {
            throw new HostOperationException(
                L.Format("engine.verify.notlinked", ("current", current)));
        }

        if (!TermService.IsRunning())
        {
            throw new HostOperationException(L.Get("engine.verify.linkedstopped"));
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
                L.Format("engine.deploy.missingdll", ("name", EngineLayout.DllFileName)));
        }

        if (!File.Exists(payloadIni))
        {
            throw new HostOperationException(
                L.Format("engine.deploy.missingini", ("name", EngineLayout.IniFileName)));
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
                L.Format("engine.collision.blocked", ("detail", report.Summary)));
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
            healthParts.Add(L.Get("engine.health.collision.none"));
            return;
        }

        healthParts.Add(collision.HasBlocking
            ? L.Get("engine.health.collision.blocking")
            : L.Get("engine.health.collision.warning"));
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

    internal static (bool Applied, string? Reason) ReadApplyReport(string primaryPath, string fallbackPath)
    {
        try
        {
            var primary = File.Exists(primaryPath) ? new FileInfo(primaryPath) : null;
            var fallback = !string.IsNullOrWhiteSpace(fallbackPath) && File.Exists(fallbackPath)
                ? new FileInfo(fallbackPath)
                : null;
            var chosen = primary is null
                ? fallback
                : fallback is null
                    ? primary
                    : fallback.LastWriteTimeUtc > primary.LastWriteTimeUtc
                        ? fallback
                        : primary;
            if (chosen is null)
            {
                return (false, null);
            }

            var text = File.ReadAllText(chosen.FullName);
            return (EngineApplyResult.IsApplied(text), EngineApplyResult.ReadReason(text));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return (false, null);
        }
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
                ? L.Format("engine.health.build.ready", ("version", termsrvVersion))
                : L.Format("engine.health.build.nosection", ("version", termsrvVersion));
        }
        catch
        {
            return L.Get("engine.health.ini.error");
        }
    }
}

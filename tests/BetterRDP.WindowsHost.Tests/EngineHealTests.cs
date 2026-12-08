using System.Security.AccessControl;
using System.Security.Principal;
using BetterRDP.Core.Models;
using BetterRDP.WindowsHost.Engine;

namespace BetterRDP.WindowsHost.Tests;

public sealed class EngineHealTests
{
    [Fact]
    public void ExtractPath_reads_leftover_message()
    {
        var path = ForeignWrapperCleanup.ExtractPath(@"Leftover RDP Wrapper: C:\Program Files\RDP Wrapper\rdpwrap.ini");
        Assert.Equal(@"C:\Program Files\RDP Wrapper\rdpwrap.ini", path);
    }

    [Fact]
    public void IsSafeLeftoverPath_rejects_system32_termsrv()
    {
        var termsrv = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "termsrv.dll");
        Assert.False(ForeignWrapperCleanup.IsSafeLeftoverPath(termsrv));
    }

    [Fact]
    public void TryRemoveWarningLeftovers_deletes_only_safe_allowlist_file()
    {
        var temp = Path.Combine(Path.GetTempPath(), "BetterRDP-heal-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        var leftover = Path.Combine(temp, "rdpwrap.ini");
        File.WriteAllText(leftover, "[Main]\r\n");
        try
        {
            var report = new EngineCollisionReport(
            [
                new EngineCollisionFinding(
                    "leftover-rdpwrap",
                    "Leftover RDP Wrapper: " + leftover,
                    EngineCollisionSeverity.Warning),
                new EngineCollisionFinding(
                    "termsrv-trust-uncertain",
                    "Nie udało się potwierdzić Authenticode",
                    EngineCollisionSeverity.Warning)
            ]);

            var removed = ForeignWrapperCleanup.TryRemoveWarningLeftovers(report);

            Assert.Contains(leftover, removed);
            Assert.False(File.Exists(leftover));
        }
        finally
        {
            if (Directory.Exists(temp))
            {
                Directory.Delete(temp, recursive: true);
            }
        }
    }

    [Fact]
    public void Apply_grants_local_service_on_temp_directory()
    {
        var temp = Path.Combine(Path.GetTempPath(), "BetterRDP-acl-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        File.WriteAllText(Path.Combine(temp, "BetterRDP.SessionEngine.ini"), "x");
        try
        {
            EngineDirectoryAcl.Apply(temp);
            var security = new DirectoryInfo(temp).GetAccessControl();
            var localService = new SecurityIdentifier(WellKnownSidType.LocalServiceSid, null).Value;
            var networkService = new SecurityIdentifier(WellKnownSidType.NetworkServiceSid, null).Value;
            var rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier))
                .Cast<FileSystemAccessRule>()
                .ToArray();
            Assert.Contains(rules, rule =>
                rule.IdentityReference.Value == localService
                && rule.AccessControlType == AccessControlType.Allow
                && rule.FileSystemRights.HasFlag(FileSystemRights.ReadAndExecute));
            Assert.Contains(rules, rule =>
                rule.IdentityReference.Value == networkService
                && rule.AccessControlType == AccessControlType.Allow
                && rule.FileSystemRights.HasFlag(FileSystemRights.ReadAndExecute));
            Assert.Contains(rules, rule =>
                rule.IdentityReference.Value == networkService
                && rule.AccessControlType == AccessControlType.Allow
                && rule.FileSystemRights.HasFlag(FileSystemRights.CreateFiles)
                && rule.InheritanceFlags == InheritanceFlags.None);
        }
        finally
        {
            if (Directory.Exists(temp))
            {
                Directory.Delete(temp, recursive: true);
            }
        }
    }
}

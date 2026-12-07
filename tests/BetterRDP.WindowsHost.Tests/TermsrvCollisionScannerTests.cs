using BetterRDP.Core.Models;
using BetterRDP.WindowsHost.Engine;

namespace BetterRDP.WindowsHost.Tests;

public sealed class TermsrvCollisionScannerTests
{
    [Fact]
    public void ClassifyServiceDll_null_for_stock_and_ours()
    {
        Assert.Null(TermsrvCollisionScanner.ClassifyServiceDll(@"%SystemRoot%\System32\termsrv.dll"));
        Assert.Null(TermsrvCollisionScanner.ClassifyServiceDll(@"C:\Program Files\BetterRDP\Engine\BetterRDP.SessionEngine.dll"));
        Assert.Null(TermsrvCollisionScanner.ClassifyServiceDll(null));
    }

    [Fact]
    public void ClassifyServiceDll_blocks_rdpwrap()
    {
        var finding = TermsrvCollisionScanner.ClassifyServiceDll(@"C:\Program Files\RDP Wrapper\rdpwrap.dll");
        Assert.NotNull(finding);
        Assert.Equal("foreign-servicedll", finding!.Code);
        Assert.Equal(EngineCollisionSeverity.Blocking, finding.Severity);
        Assert.Contains("RDP Wrapper", finding.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ClassifyServiceDll_blocks_unknown_foreign_dll()
    {
        var finding = TermsrvCollisionScanner.ClassifyServiceDll(@"D:\tools\customwrap.dll");
        Assert.NotNull(finding);
        Assert.Equal(EngineCollisionSeverity.Blocking, finding!.Severity);
        Assert.Contains("customwrap.dll", finding.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ClassifyLeftoverPaths_warns_only_existing()
    {
        var temp = Path.Combine(Path.GetTempPath(), "BetterRDP-collision-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var ini = Path.Combine(temp, "rdpwrap.ini");
            File.WriteAllText(ini, "[Main]\r\n");
            var findings = TermsrvCollisionScanner.ClassifyLeftoverPaths(
            [
                ini,
                Path.Combine(temp, "missing.dll")
            ]).ToArray();

            Assert.Single(findings);
            Assert.Equal(EngineCollisionSeverity.Warning, findings[0].Severity);
            Assert.Equal("leftover-rdpwrap", findings[0].Code);
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    [Fact]
    public void ClassifyTermsrvSignals_blocks_backup_and_bad_company()
    {
        var findings = TermsrvCollisionScanner.ClassifyTermsrvSignals(
            @"C:\Windows\System32\termsrv.dll",
            fileExists: true,
            companyName: "PatchCo",
            trustVerified: false,
            backupFilesPresent: [@"C:\Windows\System32\termsrv.dll.bak"]).ToArray();

        Assert.Contains(findings, f => f.Code == "termsrv-backup" && f.Severity == EngineCollisionSeverity.Blocking);
        Assert.Contains(findings, f => f.Code == "termsrv-untrusted" && f.Severity == EngineCollisionSeverity.Blocking);
    }

    [Fact]
    public void ClassifyTermsrvSignals_warns_when_microsoft_but_trust_uncertain()
    {
        var findings = TermsrvCollisionScanner.ClassifyTermsrvSignals(
            @"C:\Windows\System32\termsrv.dll",
            fileExists: true,
            companyName: "Microsoft Corporation",
            trustVerified: false,
            backupFilesPresent: []).ToArray();

        Assert.Single(findings);
        Assert.Equal("termsrv-trust-uncertain", findings[0].Code);
        Assert.Equal(EngineCollisionSeverity.Warning, findings[0].Severity);
    }

    [Fact]
    public void ClassifyTermsrvSignals_clean_when_trusted()
    {
        var findings = TermsrvCollisionScanner.ClassifyTermsrvSignals(
            @"C:\Windows\System32\termsrv.dll",
            fileExists: true,
            companyName: "Microsoft Corporation",
            trustVerified: true,
            backupFilesPresent: []).ToArray();

        Assert.Empty(findings);
    }

    [Fact]
    public void EngineCollisionReport_orders_blocking_first()
    {
        var report = new EngineCollisionReport(
        [
            new EngineCollisionFinding("w", "warn", EngineCollisionSeverity.Warning),
            new EngineCollisionFinding("b", "block", EngineCollisionSeverity.Blocking)
        ]);

        Assert.True(report.HasBlocking);
        Assert.Equal("b", report.Findings[0].Code);
        Assert.Contains("block", report.Summary, StringComparison.Ordinal);
    }
}

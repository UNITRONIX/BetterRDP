# Authenticode-sign BetterRDP host + engine payload when a code-signing cert is available.
# Env:
#   BETTERRDP_SIGN_THUMBPRINT  — preferred (cert in CurrentUser\My or LocalMachine\My)
#   BETTERRDP_SIGN_PFX         — path to .pfx
#   BETTERRDP_SIGN_PFX_PASSWORD
#   BETTERRDP_SIGN_TIMESTAMP   — RFC3161 URL (default Sectigo HTTPS; DigiCert's public TSA is HTTP-only)
# Exit 0 with a warning when no cert is configured (dev builds stay unsigned).

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$hostDir = Join-Path $root "artifacts\host"
$engineDll = Join-Path $hostDir "Engine\BetterRDP.SessionEngine.dll"
$hostExe = Join-Path $hostDir "BetterRDP.exe"
# DigiCert documents http://timestamp.digicert.com only; https://timestamp.digicert.com does not answer.
# Default to a reachable HTTPS RFC3161 endpoint. Override with BETTERRDP_SIGN_TIMESTAMP if needed.
$timestamp = if ($env:BETTERRDP_SIGN_TIMESTAMP) { $env:BETTERRDP_SIGN_TIMESTAMP } else { "https://timestamp.sectigo.com" }

function Find-SignTool {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} "Microsoft Visual Studio\Installer\vswhere.exe"
    if (Test-Path $vswhere) {
        $kitRoot = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.Windows10SDK.19041 -property installationPath 2>$null
    }
    $candidates = @(
        "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe"
    )
    Get-ChildItem -Path $candidates -ErrorAction SilentlyContinue |
        Sort-Object FullName -Descending |
        Select-Object -First 1 -ExpandProperty FullName
}

$signtool = Find-SignTool
if (-not $signtool) {
    Write-Warning "signtool.exe not found — skipping Authenticode."
    exit 0
}

$targets = @()
foreach ($path in @($hostExe, $engineDll)) {
    if (Test-Path $path) { $targets += $path }
}

if ($targets.Count -eq 0) {
    Write-Warning "Nothing to sign under artifacts\host. Run scripts\publish-host.ps1 first."
    exit 0
}

$thumb = $env:BETTERRDP_SIGN_THUMBPRINT
$pfx = $env:BETTERRDP_SIGN_PFX
if (-not $thumb -and -not $pfx) {
    Write-Warning "No BETTERRDP_SIGN_THUMBPRINT / BETTERRDP_SIGN_PFX — leaving binaries unsigned (dev)."
    exit 0
}

$common = @("sign", "/fd", "SHA256", "/td", "SHA256", "/tr", $timestamp, "/v")
foreach ($file in $targets) {
    if ($thumb) {
        & $signtool @common /sha1 $thumb $file
    }
    else {
        $pass = $env:BETTERRDP_SIGN_PFX_PASSWORD
        if ($pass) {
            & $signtool @common /f $pfx /p $pass $file
        }
        else {
            & $signtool @common /f $pfx $file
        }
    }
    if ($LASTEXITCODE -ne 0) {
        throw "signtool failed for $file (exit $LASTEXITCODE)"
    }
    Write-Host "Signed $file"
}

foreach ($file in $targets) {
    & $signtool verify /pa /all $file
    if ($LASTEXITCODE -ne 0) {
        throw "signtool verify failed for $file (exit $LASTEXITCODE)"
    }
    $sig = Get-AuthenticodeSignature -FilePath $file
    if ($sig.Status -ne "Valid") {
        throw "Get-AuthenticodeSignature status for $file is $($sig.Status)"
    }
    Write-Host "Verified $file ($($sig.Status))"
}

Write-Host "Authenticode signing complete (timestamp: $timestamp)."

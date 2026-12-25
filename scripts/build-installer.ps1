# Publish the host and compile BetterRDP-Setup-<version>.exe with Inno Setup.
param(
    [string]$Configuration = "Release",
    [string]$Version,
    [switch]$SkipPublish,
    [switch]$SkipNative,
    [string]$InnoCompiler
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

function Resolve-InnoCompiler([string]$explicit) {
    if ($explicit) {
        if (-not (Test-Path -LiteralPath $explicit)) {
            throw "Inno Setup compiler not found: $explicit"
        }
        return (Resolve-Path -LiteralPath $explicit).Path
    }

    $cmd = Get-Command iscc.exe -ErrorAction SilentlyContinue
    if ($cmd) {
        return $cmd.Source
    }

    $candidates = @(
        "${env:LocalAppData}\Programs\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles}\Inno Setup 6\ISCC.exe",
        "${env:LocalAppData}\Programs\Inno Setup 7\ISCC.exe",
        "${env:ProgramFiles(x86)}\Inno Setup 7\ISCC.exe",
        "${env:ProgramFiles}\Inno Setup 7\ISCC.exe"
    )

    foreach ($path in $candidates) {
        if (Test-Path -LiteralPath $path) {
            return $path
        }
    }

    throw @"
Inno Setup compiler (ISCC.exe) not found.
Install with: winget install JRSoftware.InnoSetup
Or pass -InnoCompiler path\to\ISCC.exe
"@
}

if (-not $Version) {
    $versionFile = Join-Path $root "VERSION"
    if (-not (Test-Path -LiteralPath $versionFile)) {
        throw "VERSION file missing at $versionFile. Pass -Version or restore the file (GitHub Release owns bumps)."
    }
    $Version = (Get-Content -LiteralPath $versionFile -Raw).Trim()
    if (-not $Version) {
        throw "VERSION file is empty. Pass -Version explicitly."
    }
}

$hostOut = Join-Path $root "artifacts\host"
$setupOut = Join-Path $root "artifacts\setup"
$iss = Join-Path $root "installer\BetterRDP.iss"

if (-not $SkipNative) {
    $nativeBuild = Join-Path $root "native\BetterRDP.SessionEngine\build.ps1"
    if (Test-Path -LiteralPath $nativeBuild) {
        Write-Host "Building native session engine..."
        & powershell -NoProfile -File $nativeBuild
    }
}

if (-not $SkipPublish) {
    Write-Host "Publishing host to $hostOut ..."
    & powershell -NoProfile -File (Join-Path $root "scripts\publish-host.ps1") -Version $Version
}

$exe = Join-Path $hostOut "BetterRDP.exe"
if (-not (Test-Path -LiteralPath $exe)) {
    throw "Missing $exe — publish the host before compiling the installer."
}

$iscc = Resolve-InnoCompiler $InnoCompiler
New-Item -ItemType Directory -Force -Path $setupOut | Out-Null

Write-Host "Compiling installer with $iscc (version $Version)..."
& $iscc `
    "/DMyAppVersion=$Version" `
    "/DHostPublishDir=$hostOut" `
    "/DOutputDir=$setupOut" `
    $iss

if ($LASTEXITCODE -ne 0) {
    throw "ISCC failed with exit code $LASTEXITCODE"
}

$setup = Get-ChildItem -LiteralPath $setupOut -Filter "BetterRDP-Setup-*.exe" |
    Sort-Object LastWriteTime -Descending |
    Select-Object -First 1

if (-not $setup) {
    throw "Installer EXE was not produced in $setupOut"
}

Write-Host "Installer ready: $($setup.FullName)"
$setup.FullName

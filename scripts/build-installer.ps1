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
    $csproj = Join-Path $root "src\BetterRDP.HostApp\BetterRDP.HostApp.csproj"
    [xml]$proj = Get-Content -LiteralPath $csproj
    $Version = $proj.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
    if (-not $Version) {
        $Version = "0.1.2"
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
    & powershell -NoProfile -File (Join-Path $root "scripts\publish-host.ps1")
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

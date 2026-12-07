$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root "artifacts\host"
dotnet publish (Join-Path $root "src\BetterRDP.HostApp\BetterRDP.HostApp.csproj") `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -o $out

$engineOut = Join-Path $out "Engine"
New-Item -ItemType Directory -Force -Path $engineOut | Out-Null

$nativeRoot = Join-Path $root "native\BetterRDP.SessionEngine"
$builtDll = Join-Path $nativeRoot "bin\x64\Release\BetterRDP.SessionEngine.dll"
$ini = Join-Path $nativeRoot "BetterRDP.SessionEngine.ini"
$notice = Join-Path $nativeRoot "NOTICE"

Copy-Item $ini $engineOut -Force
Copy-Item $notice $engineOut -Force

if (Test-Path $builtDll) {
    Copy-Item $builtDll $engineOut -Force
    Write-Host "Copied native engine DLL to $engineOut"
} else {
    Write-Warning "Native BetterRDP.SessionEngine.dll not built. Run native\BetterRDP.SessionEngine\build.ps1 then re-publish. INI/NOTICE were still copied."
}

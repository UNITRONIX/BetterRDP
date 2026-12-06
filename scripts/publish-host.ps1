$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
dotnet publish (Join-Path $root "src\BetterRDP.HostApp\BetterRDP.HostApp.csproj") `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -o (Join-Path $root "artifacts\host")

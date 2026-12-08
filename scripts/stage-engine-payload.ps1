# Copy a built native engine next to a host output folder and write engine.integrity.json.
# Missing DLL is not an error (Debug builds without the C++ toolchain).
param(
    [Parameter(Mandatory = $true)]
    [string]$Destination
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$nativeRoot = Join-Path $root "native\BetterRDP.SessionEngine"
$dll = Join-Path $nativeRoot "bin\x64\Release\BetterRDP.SessionEngine.dll"
$ini = Join-Path $nativeRoot "BetterRDP.SessionEngine.ini"
$notice = Join-Path $nativeRoot "NOTICE"

if (-not (Test-Path -LiteralPath $dll) -or -not (Test-Path -LiteralPath $ini)) {
    Write-Host "Engine payload not staged (native DLL not built)."
    exit 0
}

New-Item -ItemType Directory -Force -Path $Destination | Out-Null
Copy-Item -LiteralPath $dll -Destination (Join-Path $Destination "BetterRDP.SessionEngine.dll") -Force
Copy-Item -LiteralPath $ini -Destination (Join-Path $Destination "BetterRDP.SessionEngine.ini") -Force
if (Test-Path -LiteralPath $notice) {
    Copy-Item -LiteralPath $notice -Destination (Join-Path $Destination "NOTICE") -Force
}

function Get-Sha256Hex([string]$path) {
    (Get-FileHash -Algorithm SHA256 -LiteralPath $path).Hash
}

$dllOut = Join-Path $Destination "BetterRDP.SessionEngine.dll"
$iniOut = Join-Path $Destination "BetterRDP.SessionEngine.ini"
$requireSignature = $false
try {
    $sig = Get-AuthenticodeSignature -LiteralPath $dllOut
    if ($sig.Status -eq "Valid") {
        $requireSignature = $true
    }
} catch {
    $requireSignature = $false
}

$engineVersion = $null
try {
    $engineVersion = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($dllOut).FileVersion
    if ($engineVersion -match '^(\d+\.\d+\.\d+)\.0$') {
        $engineVersion = $Matches[1]
    }
} catch {
    $engineVersion = $null
}
if (-not $engineVersion) {
    $versionFile = Join-Path $root "VERSION"
    if (Test-Path -LiteralPath $versionFile) {
        $engineVersion = (Get-Content -LiteralPath $versionFile -Raw).Trim()
    }
}

$manifest = [ordered]@{
    schemaVersion    = 1
    generatedUtc     = (Get-Date).ToUniversalTime().ToString("o")
    requireSignature = $requireSignature
    engineVersion    = $engineVersion
    files            = [ordered]@{
        "BetterRDP.SessionEngine.dll" = @{ sha256 = (Get-Sha256Hex $dllOut) }
        "BetterRDP.SessionEngine.ini" = @{ sha256 = (Get-Sha256Hex $iniOut) }
    }
}
$manifest | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $Destination "engine.integrity.json") -Encoding utf8
Write-Host "Staged engine payload -> $Destination"

param([string]$Version)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root "artifacts\host"
$exeName = "BetterRDP.exe"
$shortcutName = "BetterRDP.lnk"
$versionArgs = @()
if ($Version) { $versionArgs = @("-p:Version=$Version") }

dotnet publish (Join-Path $root "src\BetterRDP.HostApp\BetterRDP.HostApp.csproj") `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -o $out `
    @versionArgs

$exePath = Join-Path $out $exeName
if (-not (Test-Path $exePath)) {
    throw "Publish did not produce $exeName in $out (AssemblyName must be BetterRDP)."
}

# Drop leftover product name from older builds.
$legacyExe = Join-Path $out "BetterRDP.HostApp.exe"
if (Test-Path $legacyExe) {
    Remove-Item $legacyExe -Force
}

$serviceStage = Join-Path $root "artifacts\service"
if (Test-Path $serviceStage) {
    Remove-Item $serviceStage -Recurse -Force
}
dotnet publish (Join-Path $root "src\BetterRDP.Service\BetterRDP.Service.csproj") `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -o $serviceStage `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    @versionArgs

$serviceExe = Join-Path $serviceStage "BetterRDP.Service.exe"
if (-not (Test-Path $serviceExe)) {
    throw "Publish did not produce BetterRDP.Service.exe in $serviceStage."
}
Copy-Item $serviceExe (Join-Path $out "BetterRDP.Service.exe") -Force

$connectorStage = Join-Path $root "artifacts\connector"
if (Test-Path $connectorStage) {
    Remove-Item $connectorStage -Recurse -Force
}
dotnet publish (Join-Path $root "src\BetterRDP.Connector\BetterRDP.Connector.csproj") `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -o $connectorStage `
    @versionArgs

$connectorExe = Join-Path $connectorStage "BetterRDP.Connector.exe"
if (-not (Test-Path $connectorExe)) {
    throw "Publish did not produce BetterRDP.Connector.exe in $connectorStage."
}
$connectorOut = Join-Path $out "Connector"
if (Test-Path $connectorOut) {
    Remove-Item $connectorOut -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $connectorOut | Out-Null
Copy-Item (Join-Path $connectorStage "*") $connectorOut -Recurse -Force

$shell = New-Object -ComObject WScript.Shell
$shortcutPath = Join-Path $out $shortcutName
$shortcut = $shell.CreateShortcut($shortcutPath)
$shortcut.TargetPath = $exePath
$shortcut.WorkingDirectory = $out
$shortcut.IconLocation = "$exePath,0"
$shortcut.Description = "BetterRDP"
$shortcut.Save()
[System.Runtime.InteropServices.Marshal]::ReleaseComObject($shell) | Out-Null

$engineOut = Join-Path $out "Engine"
New-Item -ItemType Directory -Force -Path $engineOut | Out-Null

$nativeRoot = Join-Path $root "native\BetterRDP.SessionEngine"
$builtDll = Join-Path $nativeRoot "bin\x64\Release\BetterRDP.SessionEngine.dll"
$ini = Join-Path $nativeRoot "BetterRDP.SessionEngine.ini"
$notice = Join-Path $nativeRoot "NOTICE"
$nativeBuild = Join-Path $nativeRoot "build.ps1"

if (-not (Test-Path $builtDll)) {
    if (-not (Test-Path $nativeBuild)) {
        throw "Native engine build script missing: $nativeBuild"
    }
    Write-Host "Native engine DLL missing — building..."
    & powershell -NoProfile -File $nativeBuild
}

if (-not (Test-Path $builtDll)) {
    throw "Native BetterRDP.SessionEngine.dll was not produced. Install VS C++ tools and re-run native\BetterRDP.SessionEngine\build.ps1."
}
if (-not (Test-Path $ini)) {
    throw "Missing $ini"
}

Copy-Item $ini $engineOut -Force
if (Test-Path $notice) {
    Copy-Item $notice $engineOut -Force
}
Copy-Item $builtDll $engineOut -Force
Write-Host "Copied native engine DLL to $engineOut"

# Optional Authenticode (no-op without BETTERRDP_SIGN_* cert env).
$signScript = Join-Path $PSScriptRoot "sign-release.ps1"
if (Test-Path $signScript) {
    & $signScript
}

# SHA-256 integrity manifest for Install/Enable gates.
$dllOut = Join-Path $engineOut "BetterRDP.SessionEngine.dll"
$iniOut = Join-Path $engineOut "BetterRDP.SessionEngine.ini"
if ((Test-Path $dllOut) -and (Test-Path $iniOut)) {
    function Get-Sha256Hex([string]$path) {
        (Get-FileHash -Algorithm SHA256 -Path $path).Hash
    }

    $requireSignature = $false
    try {
        $sig = Get-AuthenticodeSignature -FilePath $dllOut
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
    $manifestPath = Join-Path $engineOut "engine.integrity.json"
    $manifest | ConvertTo-Json -Depth 5 | Set-Content -Path $manifestPath -Encoding utf8
    Write-Host "Wrote integrity manifest $manifestPath (requireSignature=$requireSignature)"
}

Write-Host "Published BetterRDP -> $out ($exeName, $shortcutName)"

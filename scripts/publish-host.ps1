$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root "artifacts\host"
$exeName = "BetterRDP.exe"
$shortcutName = "BetterRDP.lnk"

dotnet publish (Join-Path $root "src\BetterRDP.HostApp\BetterRDP.HostApp.csproj") `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -o $out

$exePath = Join-Path $out $exeName
if (-not (Test-Path $exePath)) {
    throw "Publish did not produce $exeName in $out (AssemblyName must be BetterRDP)."
}

# Drop leftover product name from older builds.
$legacyExe = Join-Path $out "BetterRDP.HostApp.exe"
if (Test-Path $legacyExe) {
    Remove-Item $legacyExe -Force
}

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

Copy-Item $ini $engineOut -Force
Copy-Item $notice $engineOut -Force

if (Test-Path $builtDll) {
    Copy-Item $builtDll $engineOut -Force
    Write-Host "Copied native engine DLL to $engineOut"
} else {
    Write-Warning "Native BetterRDP.SessionEngine.dll not built. Run native\BetterRDP.SessionEngine\build.ps1 then re-publish. INI/NOTICE were still copied."
}

# Optional Authenticode (no-op without BETTERRDP_SIGN_* cert env).
$signScript = Join-Path $PSScriptRoot "sign-release.ps1"
if (Test-Path $signScript) {
    & $signScript
}

# SHA-256 integrity manifesto for Install/Enable gates.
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

    $manifest = [ordered]@{
        schemaVersion    = 1
        generatedUtc     = (Get-Date).ToUniversalTime().ToString("o")
        requireSignature = $requireSignature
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

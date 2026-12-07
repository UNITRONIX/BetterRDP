# Manual recovery helper. The Inno Setup uninstaller restores TermService in [Code]
# (BetterRDP.iss) without invoking this script, so uninstall does not depend on
# ExecutionPolicy Bypass. Keep this file for emergency repair from an elevated shell.
# If TermService still points at BetterRDP.SessionEngine.dll, restore the
# captured stock ServiceDll (or the default termsrv.dll) and restart the service.
$ErrorActionPreference = "Stop"

$parametersKey = "HKLM:\SYSTEM\CurrentControlSet\Services\TermService\Parameters"
$defaultServiceDll = "%SystemRoot%\System32\termsrv.dll"

function Get-ServiceDll {
    try {
        return (Get-ItemProperty -Path $parametersKey -Name ServiceDll -ErrorAction Stop).ServiceDll
    } catch {
        return $null
    }
}

function Test-OurServiceDll([string]$path) {
    if ([string]::IsNullOrWhiteSpace($path)) {
        return $false
    }
    $leaf = [System.IO.Path]::GetFileName($path.Trim().Trim('"'))
    return $leaf -ieq "BetterRDP.SessionEngine.dll"
}

$current = Get-ServiceDll
if (-not (Test-OurServiceDll $current)) {
    Write-Host "ServiceDll is not BetterRDP; nothing to restore."
    exit 0
}

$restorePath = $defaultServiceDll
$restoreKind = "ExpandString"
$statePath = Join-Path $PSScriptRoot "Engine\windows-state.json"
if (Test-Path -LiteralPath $statePath) {
    try {
        $snapshot = Get-Content -LiteralPath $statePath -Raw -Encoding UTF8 | ConvertFrom-Json
        if (-not [string]::IsNullOrWhiteSpace($snapshot.ServiceDll)) {
            $restorePath = [string]$snapshot.ServiceDll.Trim()
        }
        if (-not [string]::IsNullOrWhiteSpace($snapshot.ServiceDllKind)) {
            $restoreKind = [string]$snapshot.ServiceDllKind.Trim()
        }
    } catch {
        Write-Warning "Could not read windows-state.json; using default termsrv.dll."
    }
}

$valueType = if ($restoreKind -ieq "String") { "String" } else { "ExpandString" }
Set-ItemProperty -Path $parametersKey -Name ServiceDll -Value $restorePath -Type $valueType
Write-Host "Restored ServiceDll to $restorePath ($valueType)."

$term = Get-Service -Name TermService -ErrorAction Stop
$dependents = @($term.DependentServices | Where-Object { $_.Status -ne "Stopped" })

foreach ($dep in $dependents) {
    try {
        Stop-Service -InputObject $dep -Force -ErrorAction Stop
    } catch {
        Write-Warning "Could not stop dependent $($dep.Name): $_"
    }
}

try {
    if ($term.Status -ne "Stopped") {
        Stop-Service -Name TermService -Force -ErrorAction Stop
    }
} catch {
    Write-Warning "Could not stop TermService: $_"
}

try {
    Start-Service -Name TermService -ErrorAction Stop
    (Get-Service TermService).WaitForStatus("Running", [TimeSpan]::FromSeconds(40))
} catch {
    Write-Warning "Could not start TermService: $_"
    exit 1
}

foreach ($dep in $dependents) {
    try {
        $dep.Refresh()
        if ($dep.Status -eq "Running") {
            continue
        }
        Start-Service -InputObject $dep -ErrorAction Stop
        $dep.WaitForStatus("Running", [TimeSpan]::FromSeconds(40))
    } catch {
        Write-Warning "TermService started but dependent $($dep.Name) did not: $_"
    }
}

Write-Host "TermService restored and running."
exit 0

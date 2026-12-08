$ErrorActionPreference = "Stop"
$here = $PSScriptRoot
$root = Split-Path -Parent (Split-Path -Parent $here)
$outDir = Join-Path $here "bin\x64\Release"
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

$vswhere = Join-Path ${env:ProgramFiles(x86)} "Microsoft Visual Studio\Installer\vswhere.exe"
if (-not (Test-Path $vswhere)) {
    throw "vswhere.exe not found. Install Visual Studio Build Tools with C++ workload."
}

$vs = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $vs) {
    throw "Visual Studio with VC tools not found."
}

$aux = Join-Path $vs "VC\Auxiliary\Build\vcvars64.bat"
if (-not (Test-Path $aux)) {
    throw "vcvars64.bat missing at $aux"
}

$versionFile = Join-Path $root "VERSION"
$version = "1.0.0"
if (Test-Path -LiteralPath $versionFile) {
    $version = (Get-Content -LiteralPath $versionFile -Raw).Trim()
}
if (-not ($version -match '^(\d+)\.(\d+)\.(\d+)')) {
    throw "VERSION '$version' is not MAJOR.MINOR.PATCH"
}
$fileVer = "$($Matches[1]),$($Matches[2]),$($Matches[3]),0"
$header = Join-Path $here "SessionEngineVersion.h"
@"
#pragma once
#define BETTERRDP_ENGINE_VERSION $fileVer
#define BETTERRDP_ENGINE_VERSION_STR "$version\0"
"@ | Set-Content -LiteralPath $header -Encoding ascii

$cpp = Join-Path $here "SessionEngine.cpp"
$def = Join-Path $here "Export.def"
$rc = Join-Path $here "SessionEngine.rc"
$res = Join-Path $outDir "SessionEngine.res"
$dll = Join-Path $outDir "BetterRDP.SessionEngine.dll"
$objDir = $outDir
$cmd = "`"$aux`" && rc /nologo /i`"$here`" /fo`"$res`" `"$rc`" && cl /nologo /O2 /LD /EHsc /DUNICODE /D_UNICODE /Fo`"$objDir\\`" `"$cpp`" /link /DEF:`"$def`" `"$res`" Version.lib Wintrust.lib Crypt32.lib Bcrypt.lib /OUT:`"$dll`""
cmd /c $cmd
if ($LASTEXITCODE -ne 0) {
    throw "Native engine build failed with exit $LASTEXITCODE"
}

Copy-Item (Join-Path $here "BetterRDP.SessionEngine.ini") $outDir -Force
Copy-Item (Join-Path $here "NOTICE") $outDir -Force
Write-Host "Built $dll (FileVersion $version)"

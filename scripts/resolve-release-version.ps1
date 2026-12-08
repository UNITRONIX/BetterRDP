# Resolve the next BetterRDP SemVer for a GitHub-driven release.
# Policy:
#   main  + auto/major → X.0.0 (stable)
#   dev   + auto/minor → 0.Y.0 or X.Y.0 (channel / pre-release)
#   any   + patch      → hotfix (X.Y.Z+1) without a full channel bump
#   any   + none       → ship VERSION as-is (migration / republish)
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet("auto", "major", "minor", "patch", "none")]
    [string]$Bump,

    [Parameter(Mandatory = $true)]
    [string]$Branch,

    [string]$VersionFile
)

$ErrorActionPreference = "Stop"

if (-not $VersionFile) {
    $repoRoot = Split-Path -Parent $PSScriptRoot
    if (-not $repoRoot) {
        $repoRoot = (Get-Location).Path
    }
    $VersionFile = Join-Path $repoRoot "VERSION"
}

if (-not (Test-Path -LiteralPath $VersionFile)) {
    throw "VERSION file not found: $VersionFile"
}

$current = (Get-Content -LiteralPath $VersionFile -Raw).Trim()
if ($current -notmatch '^\d+\.\d+\.\d+$') {
    throw "VERSION must be MAJOR.MINOR.PATCH (got '$current')."
}

$parts = $current.Split('.')
$major = [int]$parts[0]
$minor = [int]$parts[1]
$patch = [int]$parts[2]

$resolvedBump = $Bump
if ($resolvedBump -eq "auto") {
    switch -Regex ($Branch) {
        '^refs/heads/main$' { $resolvedBump = "major"; break }
        '^main$' { $resolvedBump = "major"; break }
        '^refs/heads/dev$' { $resolvedBump = "minor"; break }
        '^dev$' { $resolvedBump = "minor"; break }
        default {
            throw "auto bump is only supported on main or dev (got branch '$Branch'). Use major/minor/patch/none."
        }
    }
}

switch ($resolvedBump) {
    "major" { $major++; $minor = 0; $patch = 0 }
    "minor" { $minor++; $patch = 0 }
    "patch" { $patch++ }
    "none" { }
    default { throw "Unsupported bump '$resolvedBump'." }
}

$next = "$major.$minor.$patch"
$isMain = $Branch -eq "main" -or $Branch -eq "refs/heads/main"
$prerelease = -not $isMain

Write-Host "VERSION $current → $next (bump=$resolvedBump, branch=$Branch, prerelease=$prerelease)"

if ($env:GITHUB_OUTPUT) {
    $flag = if ($prerelease) { "true" } else { "false" }
    @(
        "current=$current"
        "version=$next"
        "bump=$resolvedBump"
        "prerelease_flag=$flag"
    ) | Out-File -FilePath $env:GITHUB_OUTPUT -Append -Encoding utf8
}

[pscustomobject]@{
    Current    = $current
    Version    = $next
    Bump       = $resolvedBump
    Branch     = $Branch
    Prerelease = $prerelease
}

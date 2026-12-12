<#
.SYNOPSIS
  Publishes an Amazing3D release on GitHub with the Quest APK and a zipped Windows build.

.DESCRIPTION
  Build first in Unity: Android to BuildQuest\Amazing.apk and Windows to BuildWindows\.
  The script then:
    1. reads the version from ProjectSettings (Player > Version), unless -Version is given;
    2. checks that main has no unpushed commits and that both builds are newer than the last commit;
    3. zips BuildWindows into AmazingWindows.zip;
    4. creates the tag and GitHub release with ReleaseNotes\<version>.md and both files attached.

.EXAMPLE
  .\release.ps1 -DryRun      # check everything and show what would be published
  .\release.ps1 -Draft       # publish as a draft you can review on GitHub first
  .\release.ps1              # publish for real
#>
param(
    [string]$Version,
    [switch]$Draft,
    [switch]$Prerelease,
    [switch]$DryRun,
    [switch]$Force    # skip the "builds are newer than the last commit" check
)

# 'Continue', so Windows PowerShell doesn't treat a native tool's stderr (gh, git) as a fatal error;
# every step checks its own result instead.
$ErrorActionPreference = 'Continue'
$root = $PSScriptRoot
Set-Location $root
$repo = 'plaidpants/Amazing3D'

function Stop-Release([string]$msg) { Write-Host "ERROR: $msg" -ForegroundColor Red; exit 1 }

if (-not (Get-Command gh -ErrorAction SilentlyContinue)) { Stop-Release 'gh (GitHub CLI) is not installed.' }
gh auth status *> $null
if ($LASTEXITCODE -ne 0) { Stop-Release 'gh is not logged in. Run: gh auth login' }

# 1. Version from ProjectSettings
if (-not $Version) {
    $line = Select-String -Path 'ProjectSettings\ProjectSettings.asset' -Pattern '^\s*bundleVersion:\s*(\S+)' | Select-Object -First 1
    if (-not $line) { Stop-Release 'Could not read bundleVersion from ProjectSettings.asset.' }
    $Version = $line.Matches[0].Groups[1].Value
}
$codeLine = Select-String -Path 'ProjectSettings\ProjectSettings.asset' -Pattern '^\s*AndroidBundleVersionCode:\s*(\d+)' | Select-Object -First 1
$versionCode = if ($codeLine) { $codeLine.Matches[0].Groups[1].Value } else { '?' }
Write-Host "Version $Version (Quest version code $versionCode)"

$notes = Join-Path $root "ReleaseNotes\$Version.md"
if (-not (Test-Path $notes)) { Stop-Release "Missing release notes: ReleaseNotes\$Version.md" }

gh release view $Version --repo $repo *> $null
if ($LASTEXITCODE -eq 0) { Stop-Release "Release $Version already exists on GitHub. Bump the version in Unity (Player > Version)." }

# 2. Git checks
git fetch origin main --quiet
$branch = (git rev-parse --abbrev-ref HEAD).Trim()
if ($branch -ne 'main') { Stop-Release "You are on '$branch'. Switch to main first." }
$ahead = (git rev-list --count origin/main..main).Trim()
if ($ahead -ne '0') { Stop-Release "main has $ahead unpushed commit(s). Run: git push origin main" }
$behind = (git rev-list --count main..origin/main).Trim()
if ($behind -ne '0') { Stop-Release "main is $behind commit(s) behind GitHub. Run: git pull" }
$dirty = git status --porcelain -- Assets Packages
if ($dirty) { Write-Host "Warning: uncommitted changes under Assets or Packages:`n$dirty" -ForegroundColor Yellow }

# 3. Builds
$apk = Join-Path $root 'BuildQuest\Amazing.apk'
$winDir = Join-Path $root 'BuildWindows'
$winExe = Join-Path $winDir 'Amazing.exe'
if (-not (Test-Path $apk)) { Stop-Release 'BuildQuest\Amazing.apk not found. Build for Android in Unity first.' }
if (-not (Test-Path $winExe)) { Stop-Release 'BuildWindows\Amazing.exe not found. Build for Windows in Unity first.' }

# Only commits that change the game count (not notes, README or this script).
$lastCommit = [DateTimeOffset]::FromUnixTimeSeconds([long](git log -1 --format=%ct -- Assets Packages ProjectSettings)).LocalDateTime
$winData = Join-Path $winDir 'Amazing_Data\Managed\Assembly-CSharp.dll'
foreach ($f in @($apk, $winData)) {
    if ((Get-Item $f).LastWriteTime -lt $lastCommit) {
        $msg = "$f is older than the last commit ($lastCommit). Rebuild, or pass -Force."
        if ($Force) { Write-Host "Warning: $msg" -ForegroundColor Yellow } else { Stop-Release $msg }
    }
}

$outDir = Join-Path $env:TEMP "Amazing3D-release-$Version"
New-Item -ItemType Directory -Force $outDir | Out-Null
$zip = Join-Path $outDir 'AmazingWindows.zip'
Write-Host 'Zipping the Windows build...'
Compress-Archive -Path (Join-Path $winDir '*') -DestinationPath $zip -Force -ErrorAction Stop

$apkMB = [math]::Round((Get-Item $apk).Length / 1MB, 1)
$zipMB = [math]::Round((Get-Item $zip).Length / 1MB, 1)
Write-Host "  Amazing.apk         $apkMB MB"
Write-Host "  AmazingWindows.zip  $zipMB MB"

# 4. Publish
$ghArgs = @('release', 'create', $Version, $apk, $zip,
            '--repo', $repo, '--target', 'main',
            '--title', "Amazing3D $Version", '--notes-file', $notes)
if ($Draft) { $ghArgs += '--draft' }
if ($Prerelease) { $ghArgs += '--prerelease' }

if ($DryRun) {
    Write-Host "`nDry run. Would run:`n  gh $($ghArgs -join ' ')" -ForegroundColor Cyan
    exit 0
}

gh @ghArgs
if ($LASTEXITCODE -ne 0) { Stop-Release 'gh release create failed.' }
Write-Host "`nPublished: https://github.com/$repo/releases/tag/$Version" -ForegroundColor Green

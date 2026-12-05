<#
.SYNOPSIS
    Build, test and deploy RWA Explorer to a Linux server prepared with setup-server.sh.

.DESCRIPTION
    1. Runs the tests (skip with -SkipTests).
    2. Publishes the web app (framework-dependent, .NET 10) and packs it.
    3. Uploads the archive, then the server unpacks it as a new release, switches the
       "current" symlink, restarts the service and checks /health. A failed check rolls back
       to the previous release. The site stays up during the upload.

    -Setup runs setup-server.sh first (first install, or after a change to the unit or Nginx files).

    The target comes from -Server or the RWAEXPLORER_SERVER environment variable (user@host).
    SSH key authentication is expected.

.EXAMPLE
    $env:RWAEXPLORER_SERVER = "root@203.0.113.10"
    ./deploy/deploy.ps1
#>
[CmdletBinding()]
param(
    [string]$Server = $env:RWAEXPLORER_SERVER,
    [switch]$SkipTests,
    [switch]$Setup
)

$ErrorActionPreference = "Stop"

function Invoke-Checked {
    param([string]$What, [scriptblock]$Command)
    Write-Host "== $What" -ForegroundColor Cyan
    & $Command
    if ($LASTEXITCODE -ne 0) {
        throw "$What failed (exit code $LASTEXITCODE)."
    }
}

if ([string]::IsNullOrWhiteSpace($Server)) {
    throw "No target: pass -Server user@host or set RWAEXPLORER_SERVER."
}

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root "src/RwaExplorer.Web/RwaExplorer.Web.csproj"
$work = Join-Path ([System.IO.Path]::GetTempPath()) "rwaexplorer-deploy"
$publish = Join-Path $work "publish"

$commit = (git -C $root rev-parse --short HEAD).Trim()
$dirty = git -C $root status --porcelain
if ($dirty) {
    Write-Warning "Uncommitted changes: the release will not match commit $commit."
    $commit = "$commit-dirty"
}
$name = "{0}-{1}" -f (Get-Date -Format "yyyyMMdd-HHmmss"), $commit
$archive = Join-Path $work "rwaexplorer-$name.tgz"

if (-not $SkipTests) {
    Invoke-Checked "Tests" { dotnet test (Join-Path $root "RwaExplorer.slnx") --configuration Release --nologo --verbosity quiet }
}

if (Test-Path $work) {
    Remove-Item $work -Recurse -Force
}
New-Item -ItemType Directory -Path $publish | Out-Null

Invoke-Checked "Publish" { dotnet publish $project --configuration Release --output $publish --nologo --verbosity quiet /p:UseAppHost=false }
if (-not (Test-Path (Join-Path $publish "RwaExplorer.Web.dll"))) {
    throw "Publish output has no RwaExplorer.Web.dll."
}
if (-not (Test-Path (Join-Path $publish "seed/rwaexplorer.seed.db"))) {
    Write-Warning "No shipped database in the build: a server without a database will start empty."
}

Invoke-Checked "Pack" { tar -czf $archive -C $publish . }

if ($Setup) {
    $setupFiles = @(
        (Join-Path $PSScriptRoot "setup-server.sh"),
        (Join-Path $PSScriptRoot "rwaexplorer.service")
    )
    Invoke-Checked "Upload setup files" { ssh $Server "mkdir -p /tmp/rwaexplorer-setup/nginx" }
    Invoke-Checked "Upload setup files" { scp -q @setupFiles "${Server}:/tmp/rwaexplorer-setup/" }
    Invoke-Checked "Upload setup files" { scp -q (Join-Path $PSScriptRoot "nginx/rwaexplorer.conf") "${Server}:/tmp/rwaexplorer-setup/nginx/" }
    Invoke-Checked "Server setup" { ssh $Server "bash /tmp/rwaexplorer-setup/setup-server.sh && rm -rf /tmp/rwaexplorer-setup" }
}

Invoke-Checked "Upload release $name" { scp -q $archive (Join-Path $PSScriptRoot "activate-release.sh") "${Server}:/tmp/" }
Invoke-Checked "Activate release $name" { ssh $Server "bash /tmp/activate-release.sh /tmp/rwaexplorer-$name.tgz $name; s=`$?; rm -f /tmp/activate-release.sh; exit `$s" }

Remove-Item $work -Recurse -Force
Write-Host "Deployed $name" -ForegroundColor Green

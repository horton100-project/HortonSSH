# The whole release in one go: checks, build, commit, push, tag, waits for the GitHub build, signs.
#   .\tools\release.ps1 0.5.1
# Commit message for the changes not committed yet: .git\RELEASE_MSG.txt (prepared by Claude).
# Needs git, dotnet and the GitHub CLI (gh auth login). The signing step asks for the release key password.
# -NoWait: stop after pushing the tag (sign later with .\tools\release-sign.ps1 vX.Y.Z).
param([Parameter(Mandatory = $true)][string]$Version, [switch]$NoWait)
$ErrorActionPreference = 'Stop'
$repo = 'horton100-project/HortonSSH'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$Version = $Version.TrimStart('v', 'V')
$tag = "v$Version"
$proj = 'src\HortonSSH\HortonSSH.csproj'

function Step($text) { Write-Host "`n== $text" -ForegroundColor Cyan }

Step 'Checks'
if ((git rev-parse --abbrev-ref HEAD) -ne 'main') { throw 'Not on the main branch.' }
if (git tag -l $tag) { throw "The tag $tag already exists." }
if ((Get-Content $proj -Raw) -notmatch "<Version>$([regex]::Escape($Version))</Version>") { throw "HortonSSH.csproj is not version $Version." }
if (-not (Test-Path "docs\releases\$tag.md")) { throw "Release notes missing: docs\releases\$tag.md" }

Step 'Build (Release)'
dotnet build $proj -c Release --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'The build failed: nothing was published.' }

Step 'Commit and push'
if (git status --porcelain) {
    $msg = Join-Path $root '.git\RELEASE_MSG.txt'
    if (-not (Test-Path $msg)) { throw 'There are changes, but no commit message (.git\RELEASE_MSG.txt).' }
    git add -A
    if ($LASTEXITCODE -ne 0) { throw 'git add failed' }
    git commit -F $msg
    if ($LASTEXITCODE -ne 0) { throw 'git commit failed' }
    Remove-Item $msg
}
git push
if ($LASTEXITCODE -ne 0) { throw 'git push failed' }

Step "Tag $tag (starts the release build on GitHub)"
git tag $tag
git push origin $tag
if ($LASTEXITCODE -ne 0) { throw 'Pushing the tag failed.' }

if ($NoWait) { Write-Host "Sign it later: .\tools\release-sign.ps1 $tag" -ForegroundColor Yellow; return }

Step 'Waiting for the GitHub build (this takes a few minutes)'
$run = $null
for ($i = 0; $i -lt 30 -and -not $run; $i++) {
    Start-Sleep 5
    $run = gh run list -R $repo --workflow release.yml --branch $tag --limit 1 --json databaseId --jq '.[0].databaseId'
}
if (-not $run) { throw "The GitHub build did not start. Later: .\tools\release-sign.ps1 $tag" }
gh run watch $run -R $repo --exit-status
if ($LASTEXITCODE -ne 0) {
    Write-Warning ("Some builds failed (often macOS: no runner free). What is finished is signed now. " +
                   "Re-run the failed jobs on GitHub later, then: .\tools\release-sign.ps1 $tag")
}

Step 'Signing'
& (Join-Path $PSScriptRoot 'release-sign.ps1') $tag
Write-Host "`nRelease $tag is out." -ForegroundColor Green

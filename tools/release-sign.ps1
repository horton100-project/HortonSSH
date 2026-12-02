# Signs a published release: downloads its files, signs them with your release key, uploads the .sig files.
# Needs the GitHub CLI (winget install GitHub.cli, then: gh auth login).
#   .\tools\release-sign.ps1 v0.3.2
param([Parameter(Mandatory = $true)][string]$Tag)
$ErrorActionPreference = 'Stop'
$repo = 'horton100-project/HortonSSH'
$version = $Tag.TrimStart('v', 'V')
$root = Split-Path -Parent $PSScriptRoot
$work = Join-Path $env:TEMP "horton-sign-$version"
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
New-Item -ItemType Directory $work | Out-Null

gh release download $Tag -R $repo -D $work -p 'HortonSSH*'
if ($LASTEXITCODE -ne 0) { throw 'download failed' }
$files = Get-ChildItem $work -File | Where-Object { $_.Name -notmatch '\.(sha256|sig)$' } | ForEach-Object FullName

dotnet run --project (Join-Path $root 'tools\ReleaseSign') -- sign $version @files
if ($LASTEXITCODE -ne 0) { throw 'signing failed' }
dotnet run --project (Join-Path $root 'tools\ReleaseSign') -- verify $version @files
if ($LASTEXITCODE -ne 0) { throw 'verification failed' }

gh release upload $Tag -R $repo --clobber (Get-ChildItem $work -Filter '*.sig' | ForEach-Object FullName)
if ($LASTEXITCODE -ne 0) { throw 'upload failed' }
Write-Host "Signed and uploaded: $Tag" -ForegroundColor Green

<#
.SYNOPSIS
    Publishes a self-contained single-file build of the service (win-x64).
.DESCRIPTION
    Produces WebmAutoConvertor.exe plus the external ffmpeg\ folder and appsettings.json
    in the output directory. Requires the .NET 8 SDK and a prior run of fetch-ffmpeg.ps1.
#>
[CmdletBinding()]
param(
    [string]$Output = '',
    [switch]$NoReadyToRun
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repoRoot 'src\WebmAutoConvertor\WebmAutoConvertor.csproj'
if (-not $Output) { $Output = Join-Path $repoRoot 'publish' }

$ffmpeg = Join-Path $repoRoot 'ffmpeg\ffmpeg.exe'
if (-not (Test-Path $ffmpeg)) {
    Write-Warning "ffmpeg.exe not found at $ffmpeg. Run scripts\fetch-ffmpeg.ps1 first, or the published service won't convert."
}

$dotnet = Join-Path $env:USERPROFILE '.dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) {
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if (-not $cmd) { throw "dotnet SDK not found. Install the .NET 8 SDK." }
    $dotnet = $cmd.Source
}

$env:DOTNET_ROOT = Split-Path -Parent $dotnet
$env:DOTNET_MULTILEVEL_LOOKUP = '0'

$r2r = if ($NoReadyToRun) { 'false' } else { 'true' }

Write-Host "Publishing to $Output ..."
& $dotnet publish $project `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:PublishReadyToRun=$r2r `
    -o $Output
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE." }

Write-Host "Published. Contents:"
Get-ChildItem -Path $Output | Select-Object Name, Length | Format-Table -AutoSize

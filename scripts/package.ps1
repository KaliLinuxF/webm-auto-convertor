<#
.SYNOPSIS
    Assembles a ready-to-ship end-user package (no dev tools required to install).
.DESCRIPTION
    Combines the self-contained publish output with the double-click installer, producing
    dist\WebmAutoConvertor\ and a zip. The end user extracts the zip and runs Install.cmd.
    Run scripts\publish.ps1 first.
#>
[CmdletBinding()]
param(
    [string]$Version = '1.0.0'
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$publish = Join-Path $repoRoot 'publish'
$installer = Join-Path $repoRoot 'installer'
$dist = Join-Path $repoRoot 'dist'
$pkg = Join-Path $dist 'WebmAutoConvertor'

if (-not (Test-Path (Join-Path $publish 'WebmAutoConvertor.exe'))) {
    throw "publish\WebmAutoConvertor.exe not found. Run scripts\publish.ps1 first."
}
if (-not (Test-Path (Join-Path $publish 'ffmpeg\ffmpeg.exe'))) {
    throw "publish\ffmpeg\ffmpeg.exe not found. Run scripts\fetch-ffmpeg.ps1 then scripts\publish.ps1."
}

if (Test-Path -LiteralPath $pkg) { Remove-Item -LiteralPath $pkg -Recurse -Force }
New-Item -ItemType Directory -Force -Path $pkg | Out-Null

# Application files (self-contained: exe + external appsettings + ffmpeg)
Copy-Item (Join-Path $publish 'WebmAutoConvertor.exe') $pkg -Force
Copy-Item (Join-Path $publish 'appsettings.json') $pkg -Force
Copy-Item (Join-Path $publish 'ffmpeg') $pkg -Recurse -Force

# Installer launchers
Copy-Item (Join-Path $installer 'Install.cmd') $pkg -Force
Copy-Item (Join-Path $installer 'Uninstall.cmd') $pkg -Force
Copy-Item (Join-Path $installer 'Install-Service.ps1') $pkg -Force
Copy-Item (Join-Path $installer 'Uninstall-Service.ps1') $pkg -Force
Copy-Item (Join-Path $installer 'README.txt') $pkg -Force

$zip = Join-Path $dist "WebmAutoConvertor-$Version.zip"
if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }
Compress-Archive -Path (Join-Path $pkg '*') -DestinationPath $zip -Force

Write-Host "Package: $pkg"
Write-Host "Zip    : $zip"
Get-ChildItem $pkg | Select-Object Name, @{n='MB';e={[math]::Round($_.Length/1MB,2)}} | Format-Table -AutoSize
Write-Host "Hand the zip to the user: extract, then double-click Install.cmd."

<#
.SYNOPSIS
    Removes the WebM Auto-Convertor service (end-user uninstaller).
.DESCRIPTION
    Stops and deletes the service, removes the installed program files, the ProgramData logs/ledger,
    and the Event Log source. Never touches your watch or output folders. Launched by Uninstall.cmd,
    which handles elevation.
#>
[CmdletBinding()]
param(
    [string]$InstallDir = 'C:\Program Files\WebmAutoConvertor',
    [switch]$Silent
)

$ErrorActionPreference = 'Stop'
$ServiceName = 'WebmAutoConvertor'

function Test-Admin {
    $id = [Security.Principal.WindowsIdentity]::GetCurrent()
    (New-Object Security.Principal.WindowsPrincipal($id)).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

if (-not (Test-Admin)) {
    throw "Administrator rights required. Run Uninstall.cmd (it elevates automatically)."
}

$svc = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if ($svc) {
    if ($svc.Status -ne 'Stopped') { Stop-Service -Name $ServiceName -Force -ErrorAction SilentlyContinue }
    sc.exe delete $ServiceName | Out-Null
    Start-Sleep -Seconds 1
    Write-Host "Service removed."
} else {
    Write-Host "Service was not installed."
}

if (Test-Path $InstallDir) {
    Remove-Item -Path $InstallDir -Recurse -Force -ErrorAction SilentlyContinue
    Write-Host "Removed $InstallDir."
}

$dataRoot = Join-Path $env:ProgramData $ServiceName
if (Test-Path $dataRoot) {
    Remove-Item -Path $dataRoot -Recurse -Force -ErrorAction SilentlyContinue
    Write-Host "Removed logs and ledger."
}

try {
    if ([System.Diagnostics.EventLog]::SourceExists($ServiceName)) {
        Remove-EventLog -Source $ServiceName
    }
} catch { Write-Warning "Event Log source: $($_.Exception.Message)" }

$done = "Сервис WebM Auto-Convertor удалён. Ваши папки с видео не тронуты."
Write-Host $done
if (-not $Silent) {
    Add-Type -AssemblyName System.Windows.Forms
    [void][System.Windows.Forms.MessageBox]::Show($done, 'WebM Auto-Convertor', 'OK', 'Information')
}

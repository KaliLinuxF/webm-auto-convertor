<#
.SYNOPSIS
    End-user installer for the WebM Auto-Convertor service.
.DESCRIPTION
    Installs the service from the folder this script lives in (the extracted package). When run
    without -WatchFolder and without -Silent it shows a graphical folder picker. Picks the service
    identity automatically (LocalSystem for neutral folders, the owning user for personal folders).
    Normally launched by Install.cmd, which handles elevation.
.PARAMETER DryRun
    Assembles files into a temp InstallDir and writes the config, but does NOT touch the Service
    Control Manager, Event Log, or ACLs. Used for testing.
#>
[CmdletBinding()]
param(
    [string]$WatchFolder = '',
    [string]$OutputFolder = '',
    [string]$Format = 'mp4',
    [object]$DeleteOriginal = $null,
    [string]$SourceDir = '',
    [string]$InstallDir = 'C:\Program Files\WebmAutoConvertor',
    [string]$ServiceAccount = '',
    [switch]$Silent,
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
$ServiceName = 'WebmAutoConvertor'
$DisplayName = 'WebM Auto-Convertor'
$Description = 'Watches a folder and automatically converts incoming .webm files to MP4.'

trap {
    $msg = $_.Exception.Message
    Write-Host "ERROR: $msg"
    try {
        Add-Type -AssemblyName System.Windows.Forms
        [void][System.Windows.Forms.MessageBox]::Show("Ошибка установки:`n$msg", 'WebM Auto-Convertor', 'OK', 'Error')
    } catch { }
    exit 1
}

if (-not $SourceDir) { $SourceDir = $PSScriptRoot }
$srcExe = Join-Path $SourceDir 'WebmAutoConvertor.exe'
if (-not (Test-Path $srcExe)) {
    throw "WebmAutoConvertor.exe not found next to this installer ($srcExe)."
}

function Test-Admin {
    $id = [Security.Principal.WindowsIdentity]::GetCurrent()
    (New-Object Security.Principal.WindowsPrincipal($id)).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Show-Info($message, $title = 'WebM Auto-Convertor') {
    if ($Silent) { Write-Host $message; return }
    [void][System.Windows.Forms.MessageBox]::Show($message, $title, 'OK', 'Information')
}

if (-not $DryRun -and -not (Test-Admin)) {
    throw "Administrator rights required. Run Install.cmd (it elevates automatically)."
}

# Interactive prompts (folder picker + delete-original choice)
$interactive = -not $Silent -and -not $WatchFolder
if ($interactive) {
    Add-Type -AssemblyName System.Windows.Forms
    $dlg = New-Object System.Windows.Forms.FolderBrowserDialog
    $dlg.Description = 'Выберите папку, за которой следить (куда вы будете кидать .webm файлы)'
    $dlg.SelectedPath = 'C:\'
    if ($dlg.ShowDialog() -ne [System.Windows.Forms.DialogResult]::OK) {
        Write-Host "Cancelled."
        return
    }
    $WatchFolder = $dlg.SelectedPath

    if ($null -eq $DeleteOriginal) {
        $ans = [System.Windows.Forms.MessageBox]::Show(
            'Удалять исходный .webm после успешной конвертации?' + [Environment]::NewLine +
            '(Да — удалять, Нет — оставлять оригинал)',
            'WebM Auto-Convertor', 'YesNo', 'Question')
        $DeleteOriginal = ($ans -eq [System.Windows.Forms.DialogResult]::Yes)
    }
}

if (-not $WatchFolder) { $WatchFolder = 'C:\WebmInbox' }
if ($null -eq $DeleteOriginal) { $DeleteOriginal = $false }
$DeleteOriginal = [bool]$DeleteOriginal

function Grant-LogonAsService([string]$accountSid) {
    $tmp = Join-Path $env:TEMP ("secpol_" + [Guid]::NewGuid().ToString('N'))
    $cfg = "$tmp.inf"; $db = "$tmp.sdb"
    secedit /export /cfg $cfg /areas USER_RIGHTS | Out-Null
    $content = Get-Content $cfg
    $line = $content | Where-Object { $_ -match '^SeServiceLogonRight' }
    if ($line) {
        if ($line -notmatch [Regex]::Escape($accountSid)) {
            $content = $content -replace '^(SeServiceLogonRight.*)', "`$1,*$accountSid"
        }
    } else {
        $content += "SeServiceLogonRight = *$accountSid"
    }
    Set-Content -Path $cfg -Value $content -Encoding Unicode
    secedit /configure /db $db /cfg $cfg /areas USER_RIGHTS | Out-Null
    Remove-Item "$tmp*" -Force -ErrorAction SilentlyContinue
}

function Get-ProfileUser([string]$path) {
    $full = [IO.Path]::GetFullPath($path)
    $usersRoot = [IO.Path]::GetFullPath((Join-Path $env:SystemDrive 'Users'))
    if ($full.StartsWith($usersRoot, [StringComparison]::OrdinalIgnoreCase)) {
        $seg = ($full.Substring($usersRoot.Length).TrimStart('\') -split '\\')[0]
        if ($seg -and $seg -ne 'Public') { return $seg }
    }
    return $null
}

# Resolve folders
$WatchFolder = [IO.Path]::GetFullPath($WatchFolder)
if (-not $OutputFolder) { $OutputFolder = Join-Path $WatchFolder 'converted' }
$OutputFolder = [IO.Path]::GetFullPath($OutputFolder)

if ($DryRun) {
    $InstallDir = Join-Path $env:TEMP ('WebmAutoConvertor_dryrun_' + [Guid]::NewGuid().ToString('N'))
}

# Stop & remove existing service (skip in dry run)
if (-not $DryRun) {
    $existing = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
    if ($existing) {
        if ($existing.Status -ne 'Stopped') { Stop-Service -Name $ServiceName -Force -ErrorAction SilentlyContinue }
        sc.exe delete $ServiceName | Out-Null
        Start-Sleep -Seconds 2
    }
}

Write-Host "Installing to $InstallDir ..."
New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
Copy-Item -Path (Join-Path $SourceDir 'WebmAutoConvertor.exe') -Destination $InstallDir -Force
Copy-Item -Path (Join-Path $SourceDir 'appsettings.json') -Destination $InstallDir -Force
Copy-Item -Path (Join-Path $SourceDir 'ffmpeg') -Destination $InstallDir -Recurse -Force

New-Item -ItemType Directory -Force -Path $WatchFolder  | Out-Null
New-Item -ItemType Directory -Force -Path $OutputFolder | Out-Null

# Write configuration
$cfgPath = Join-Path $InstallDir 'appsettings.json'
$json = Get-Content $cfgPath -Raw | ConvertFrom-Json
$json.Converter.WatchFolder = $WatchFolder
$json.Converter.OutputFolder = $OutputFolder
$json.Converter.Format = $Format
$json.Converter.DeleteOriginal = $DeleteOriginal
$json | ConvertTo-Json -Depth 10 | Set-Content -Path $cfgPath -Encoding UTF8
Write-Host "Watch folder : $WatchFolder"
Write-Host "Output folder: $OutputFolder"
Write-Host "Delete original: $DeleteOriginal"

if ($DryRun) {
    Write-Host "DRY RUN complete. Files staged at $InstallDir (no service created)."
    return
}

# Event Log source
try {
    if (-not [System.Diagnostics.EventLog]::SourceExists($ServiceName)) {
        New-EventLog -LogName Application -Source $ServiceName
    }
} catch { Write-Warning "Event Log source: $($_.Exception.Message)" }

# ProgramData
$dataRoot = Join-Path $env:ProgramData $ServiceName
New-Item -ItemType Directory -Force -Path (Join-Path $dataRoot 'logs') | Out-Null

# Identity
$credential = $null
$aclPrincipal = 'SYSTEM'
$profileUser = Get-ProfileUser $WatchFolder
if ($ServiceAccount) {
    $credential = Get-Credential -UserName $ServiceAccount -Message "Password for $ServiceAccount"
    $aclPrincipal = $ServiceAccount
} elseif ($profileUser) {
    $acct = "$env:COMPUTERNAME\$profileUser"
    $credential = Get-Credential -UserName $acct -Message "Введите пароль Windows для $acct (чтобы сервис мог читать $WatchFolder)"
    $aclPrincipal = $acct
}

try { icacls $dataRoot /grant ("{0}:(OI)(CI)M" -f $aclPrincipal) /T | Out-Null }
catch { Write-Warning "ACL on ${dataRoot}: $($_.Exception.Message)" }

# Create + start service
$binPath = '"{0}"' -f (Join-Path $InstallDir 'WebmAutoConvertor.exe')
$newServiceArgs = @{
    Name           = $ServiceName
    BinaryPathName = $binPath
    DisplayName    = $DisplayName
    Description    = $Description
    StartupType    = 'Automatic'
}
if ($credential) { $newServiceArgs.Credential = $credential }

New-Service @newServiceArgs | Out-Null

if ($credential) {
    try {
        $sid = (New-Object System.Security.Principal.NTAccount($credential.UserName)).Translate([System.Security.Principal.SecurityIdentifier]).Value
        Grant-LogonAsService $sid
    } catch { Write-Warning "Grant logon-as-service: $($_.Exception.Message)" }
}

sc.exe failure $ServiceName reset= 86400 actions= restart/5000/restart/5000/restart/60000 | Out-Null
Start-Service -Name $ServiceName

$msg = "Сервис установлен и запущен." + [Environment]::NewLine +
       "Кидайте .webm в:  $WatchFolder" + [Environment]::NewLine +
       "Результат появится в:  $OutputFolder"
Write-Host $msg
Show-Info $msg

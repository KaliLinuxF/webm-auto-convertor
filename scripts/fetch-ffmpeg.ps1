<#
.SYNOPSIS
    Downloads a static ffmpeg build and places ffmpeg.exe / ffprobe.exe into the repo's ffmpeg\ folder.
.DESCRIPTION
    Defaults to the gyan.dev release-essentials build and verifies the download against the
    publisher's companion .sha256 file. Run this once before building so the binaries get
    copied next to the published executable.
#>
[CmdletBinding()]
param(
    [string]$Url = 'https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip',
    [string]$Sha256Url = 'https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip.sha256',
    [string]$Sha256 = ''
)

$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$repoRoot = Split-Path -Parent $PSScriptRoot
$ffmpegDir = Join-Path $repoRoot 'ffmpeg'
New-Item -ItemType Directory -Force -Path $ffmpegDir | Out-Null

$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ffmpeg_" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $tmp | Out-Null
$zip = Join-Path $tmp 'ffmpeg.zip'

try {
    Write-Host "Downloading ffmpeg from $Url ..."
    Invoke-WebRequest -Uri $Url -OutFile $zip -UseBasicParsing

    if (-not $Sha256 -and $Sha256Url) {
        try {
            $raw = (Invoke-WebRequest -Uri $Sha256Url -UseBasicParsing).Content
            $Sha256 = ($raw -split '\s+')[0].Trim()
        } catch {
            Write-Warning "Could not fetch published checksum: $($_.Exception.Message)"
        }
    }

    $actual = (Get-FileHash -Path $zip -Algorithm SHA256).Hash
    if ($Sha256) {
        if ($actual -ieq $Sha256) {
            Write-Host "Checksum verified: $actual"
        } else {
            throw "Checksum mismatch. Expected $Sha256 but got $actual."
        }
    } else {
        Write-Warning "No checksum available to verify against. Downloaded SHA256: $actual"
    }

    Write-Host "Extracting ..."
    Expand-Archive -Path $zip -DestinationPath $tmp -Force

    $ffmpeg = Get-ChildItem -Path $tmp -Recurse -Filter 'ffmpeg.exe' | Select-Object -First 1
    $ffprobe = Get-ChildItem -Path $tmp -Recurse -Filter 'ffprobe.exe' | Select-Object -First 1
    if (-not $ffmpeg) { throw "ffmpeg.exe not found in the downloaded archive." }

    Copy-Item -Path $ffmpeg.FullName -Destination (Join-Path $ffmpegDir 'ffmpeg.exe') -Force
    if ($ffprobe) {
        Copy-Item -Path $ffprobe.FullName -Destination (Join-Path $ffmpegDir 'ffprobe.exe') -Force
    } else {
        Write-Warning "ffprobe.exe not found; output validity probe will fall back to a size check."
    }

    $version = (& (Join-Path $ffmpegDir 'ffmpeg.exe') -version)[0]
    Write-Host $version
    Write-Host "ffmpeg installed to $ffmpegDir"
}
finally {
    Remove-Item -Path $tmp -Recurse -Force -ErrorAction SilentlyContinue
}

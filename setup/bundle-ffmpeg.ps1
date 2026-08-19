# Puts ffmpeg.exe next to the published app so the installer does not need a first-run download.
param(
    [Parameter(Mandatory = $true)]
    [string] $DestinationDir
)

$ErrorActionPreference = "Stop"

$tools = Join-Path $DestinationDir "tools"
$target = Join-Path $tools "ffmpeg.exe"
if (Test-Path $target) {
    Write-Host "FFmpeg already at $target"
    return
}

New-Item -ItemType Directory -Force -Path $tools | Out-Null

$local = Join-Path $env:LOCALAPPDATA "TICPIC\ffmpeg\ffmpeg.exe"
if (Test-Path $local) {
    Copy-Item $local $target -Force
    Write-Host "FFmpeg copied from LocalAppData ($([math]::Round((Get-Item $target).Length / 1MB, 1)) MB)"
    return
}

$cacheDir = Join-Path $PSScriptRoot ".cache"
New-Item -ItemType Directory -Force -Path $cacheDir | Out-Null
$zipPath = Join-Path $cacheDir "ffmpeg-release-essentials.zip"
$url = "https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip"

if (-not (Test-Path $zipPath) -or (Get-Item $zipPath).Length -lt 10MB) {
    Write-Host "Downloading FFmpeg essentials..."
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    Invoke-WebRequest -Uri $url -OutFile $zipPath -UseBasicParsing
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
try {
    $entry = $zip.Entries | Where-Object { $_.Name -eq "ffmpeg.exe" } | Select-Object -First 1
    if (-not $entry) {
        throw "ffmpeg.exe not found in $zipPath"
    }
    [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $target, $true)
}
finally {
    $zip.Dispose()
}

if (-not (Test-Path $target)) {
    throw "Failed to extract ffmpeg.exe"
}

Write-Host "FFmpeg bundled ($([math]::Round((Get-Item $target).Length / 1MB, 1)) MB)"

# Publish a self-contained win-x64 build and compile the Inno Setup installer.
$ErrorActionPreference = "Stop"

$root = Resolve-Path (Join-Path $PSScriptRoot "..")
$publish = Join-Path $root "publish\win-x64"
$iss = Join-Path $root "setup\ticpic.iss"

$iscc = @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1

if (-not $iscc) {
    throw "Inno Setup не найден. Установите: winget install JRSoftware.InnoSetup"
}

Write-Host "Publishing self-contained win-x64..."
if (Test-Path $publish) {
    Remove-Item $publish -Recurse -Force
}

dotnet publish (Join-Path $root "Ticpic.App\Ticpic.App.csproj") `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishReadyToRun=true `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -o $publish

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed"
}

$exe = Join-Path $publish "TICPIC.exe"
if (-not (Test-Path $exe)) {
    throw "Publish folder is missing TICPIC.exe"
}

Write-Host "Bundling FFmpeg..."
& (Join-Path $PSScriptRoot "bundle-ffmpeg.ps1") -DestinationDir $publish

Write-Host "Compiling installer with $iscc ..."
& $iscc $iss
if ($LASTEXITCODE -ne 0) {
    throw "ISCC failed"
}

Get-ChildItem (Join-Path $root "dist") -Filter "TICPIC-Setup-*.exe" |
    ForEach-Object { Write-Host "Installer: $($_.FullName) ($([math]::Round($_.Length / 1MB, 1)) MB)" }

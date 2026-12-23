#requires -Version 5.1
<#
.SYNOPSIS
  Fetch the binary dependencies that are not committed to this repository:
    - FFmpeg + ffprobe            -> Assets/StreamingAssets/ffmpeg/
    - oadec (Atmos -> ADM BWF)    -> Assets/StreamingAssets/ffmpeg/
    - harletty (DTS / DTS:X)      -> Assets/StreamingAssets/ffmpeg/
    - Steam Audio Unity 4.8.1     -> Assets/Plugins/SteamAudio/
.PARAMETER FfmpegUrl
  Any Windows FFmpeg zip that contains ffmpeg.exe and ffprobe.exe.
  Default: gyan.dev "release essentials" (GPLv3 build).
.PARAMETER SteamAudioUrl
  Default: official Steam Audio v4.8.1 Unity plugin zip (Apache-2.0).
.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\fetch-deps.ps1
#>
param(
    [string]$FfmpegUrl = "https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip",
    [string]$SteamAudioUrl = "https://github.com/ValveSoftware/steam-audio/releases/download/v4.8.1/steamaudio_unity_4.8.1.zip",
    [string]$OadecUrl = "https://github.com/blast1see/oadec/releases/download/v0.18.0/oadec-v0.18.0-windows-x64.zip",
    [string]$HarlettyUrl = "https://github.com/harletty/harletty-bridge/releases/download/v0.10.0/harletty-cli-v0.10.0-windows-x86_64.zip",
    [switch]$SkipFfmpeg,
    [switch]$SkipOadec,
    [switch]$SkipHarletty,
    [switch]$SkipSteamAudio
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$root = Split-Path -Parent $PSScriptRoot
$tmp = Join-Path $env:TEMP ("st-deps-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Force -Path $tmp | Out-Null

function Get-Zip([string]$url, [string]$name) {
    $zip = Join-Path $tmp ($name + ".zip")
    Write-Host "Downloading $name from $url ..."
    Invoke-WebRequest -Uri $url -OutFile $zip -UseBasicParsing
    $dest = Join-Path $tmp $name
    Expand-Archive -Path $zip -DestinationPath $dest -Force
    return $dest
}

try {
    if (-not $SkipFfmpeg) {
        $ff = Get-Zip $FfmpegUrl "ffmpeg"
        $exes = Get-ChildItem $ff -Recurse -Filter "ffmpeg.exe" | Select-Object -First 1
        $probes = Get-ChildItem $ff -Recurse -Filter "ffprobe.exe" | Select-Object -First 1
        if (-not $exes -or -not $probes) { throw "ffmpeg.exe / ffprobe.exe not found in the archive" }
        $outDir = Join-Path $root "Assets\StreamingAssets\ffmpeg"
        New-Item -ItemType Directory -Force -Path $outDir | Out-Null
        Copy-Item $exes.FullName (Join-Path $outDir "ffmpeg.exe") -Force
        Copy-Item $probes.FullName (Join-Path $outDir "ffprobe.exe") -Force
        Write-Host ("FFmpeg installed: " + (& (Join-Path $outDir "ffmpeg.exe") -version 2>&1 | Select-Object -First 1))
    }

    if (-not $SkipOadec) {
        $oa = Get-Zip $OadecUrl "oadec"
        $oadec = Get-ChildItem $oa -Recurse -Filter "oadec.exe" | Select-Object -First 1
        if (-not $oadec) { throw "oadec.exe not found in the archive" }
        $outDir = Join-Path $root "Assets\StreamingAssets\ffmpeg"
        New-Item -ItemType Directory -Force -Path $outDir | Out-Null
        Copy-Item $oadec.FullName (Join-Path $outDir "oadec.exe") -Force
        Write-Host ("oadec installed: " + (& (Join-Path $outDir "oadec.exe") --version 2>&1 | Select-Object -First 1))
    }

    if (-not $SkipHarletty) {
        $hl = Get-Zip $HarlettyUrl "harletty"
        $harletty = Get-ChildItem $hl -Recurse -Filter "harletty.exe" | Select-Object -First 1
        if (-not $harletty) { throw "harletty.exe not found in the archive" }
        $outDir = Join-Path $root "Assets\StreamingAssets\ffmpeg"
        New-Item -ItemType Directory -Force -Path $outDir | Out-Null
        Copy-Item $harletty.FullName (Join-Path $outDir "harletty.exe") -Force
        Write-Host ("harletty installed: " + (& (Join-Path $outDir "harletty.exe") --version 2>&1 | Select-Object -First 1))
    }

    if (-not $SkipSteamAudio) {
        $sa = Get-Zip $SteamAudioUrl "steamaudio"
        $plugin = Get-ChildItem $sa -Recurse -Directory -Filter "SteamAudio" |
                  Where-Object { $_.Name -eq "SteamAudio" -and (Test-Path (Join-Path $_.FullName "Scripts")) } |
                  Select-Object -First 1
        if (-not $plugin) { throw "SteamAudio plugin folder not found in the archive (expected Assets/Plugins/SteamAudio)" }
        $outDir = Join-Path $root "Assets\Plugins\SteamAudio"
        if (Test-Path $outDir) { Remove-Item $outDir -Recurse -Force }
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $outDir) | Out-Null
        Copy-Item $plugin.FullName $outDir -Recurse -Force
        Write-Host "Steam Audio 4.8.1 installed -> $outDir"
    }
    Write-Host "Done. Open the project with Unity 2022.3.22f1c1."
}
finally {
    Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
}

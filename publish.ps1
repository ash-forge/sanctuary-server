#Requires -Version 5.1
# Copyright (C) 2026 Daniel Elliott / Barrer Software. All rights reserved.
<#
.SYNOPSIS
    Publishes clean self-contained single-file Sanctuary Server win-x64 & linux-x64 packages,
    compiles the Windows Inno Setup installer (if ISCC.exe is installed), and generates SHA256SUMS.txt.
#>
[CmdletBinding()]
param(
    [string]$Version = "2.3.0",
    [string]$OutRoot = "dist",
    [string]$HavenCppDir = "C:\Users\admin\source\haven-cpp",
    [string]$HavenDiffDir = "C:\Users\admin\source\haven-diffusion-cpp",
    [string]$HavenVoiceDir = "C:\Users\admin\source\haven-voice-cpp"
)

$ErrorActionPreference = "Stop"
$RepoRoot = $PSScriptRoot
$OutDir = Join-Path $RepoRoot $OutRoot
$Csproj = Join-Path $RepoRoot "sanctuary-server.csproj"

function Info($m) { Write-Host "[sanctuary-publish] $m" -ForegroundColor Cyan }
function Ok($m)   { Write-Host "[sanctuary-publish] $m" -ForegroundColor Green }

function Sanitize-Stage([string]$stageDir) {
    # Remove debug symbols, database/vault files & unneeded metadata
    Get-ChildItem -Path $stageDir -Include "*.pdb","*.deps.json","*.runtimeconfig.json","web.config","*.hmb","*.hmb.tmp","*.db","*.db-wal","*.db-shm" -Recurse -ErrorAction SilentlyContinue |
        Remove-Item -Force -ErrorAction SilentlyContinue

    # Guarantee zero private uploads, user-uploaded avatars, or legacy APKs ever enter a release package
    $uploadsDir = Join-Path $stageDir "wwwroot\uploads"
    if (Test-Path $uploadsDir) {
        Remove-Item -Path $uploadsDir -Recurse -Force
    }
    New-Item -ItemType Directory -Force -Path $uploadsDir | Out-Null
    Set-Content -Path (Join-Path $uploadsDir ".gitkeep") -Value "" -Encoding ASCII

    $avatarsDir = Join-Path $stageDir "wwwroot\avatars"
    if (Test-Path $avatarsDir) {
        Remove-Item -Path $avatarsDir -Recurse -Force
    }
    New-Item -ItemType Directory -Force -Path $avatarsDir | Out-Null
    Set-Content -Path (Join-Path $avatarsDir ".gitkeep") -Value "" -Encoding ASCII

    $legacyApk = Join-Path $stageDir "wwwroot\sanctuary-mobile.apk"
    if (Test-Path $legacyApk) { Remove-Item -Force $legacyApk }

    # Seed clean default appsettings.json strictly from appsettings.example.json (NEVER local appsettings.json!)
    $exampleCfg = Join-Path $RepoRoot "appsettings.example.json"
    Copy-Item -Force $exampleCfg (Join-Path $stageDir "appsettings.example.json")
    Copy-Item -Force $exampleCfg (Join-Path $stageDir "appsettings.json")
    Copy-Item -Force (Join-Path $RepoRoot "README.md") (Join-Path $stageDir "README.md")
}

function Stage-WindowsEngines([string]$stageDir) {
    $binDir = Join-Path $stageDir "bin"
    New-Item -ItemType Directory -Force -Path $binDir | Out-Null

    $engines = @(
        @{ Name = "haven-server.exe (haven-cpp)"; Path = (Join-Path $HavenCppDir "build\haven-server.exe") },
        @{ Name = "haven-diff-server.exe (haven-diffusion)"; Path = (Join-Path $HavenDiffDir "build\haven-diff-server.exe") },
        @{ Name = "haven-voice-server.exe (haven-voice)"; Path = (Join-Path $HavenVoiceDir "build\haven-voice-server.exe") }
    )
    foreach ($eng in $engines) {
        if (Test-Path $eng.Path) {
            Copy-Item -Force $eng.Path $binDir
            Info "Bundled $($eng.Name) ($((Get-Item $eng.Path).Length) bytes)"
        } else {
            Write-Warning "Engine binary not found (skipping): $($eng.Path)"
        }
    }

    # Bundle required LLVM-MinGW UCRT runtime DLLs so clean Windows PCs need zero runtime installs
    foreach ($dll in @("libc++.dll", "libunwind.dll", "libomp.dll")) {
        $srcDll = ($env:PATH -split ';') | ForEach-Object { if ($_) { Join-Path $_ $dll } } | Where-Object { Test-Path $_ } | Select-Object -First 1
        if ($srcDll) {
            Copy-Item -Force $srcDll $binDir
            Info "Bundled runtime DLL: $dll ($((Get-Item $srcDll).Length) bytes)"
        } else {
            Write-Warning "LLVM-MinGW runtime DLL not found in PATH: $dll"
        }
    }
}

function Assert-CleanStage([string]$stageDir) {
    $forbidden = Get-ChildItem -Path $stageDir -Recurse -Force -ErrorAction SilentlyContinue | Where-Object {
        ($_.Name -match '\.(hmb|hmb\.tmp|db|db-wal|db-shm|sqlite)$') -or
        ($_.FullName -match 'wwwroot\\(uploads|avatars)\\' -and $_.Name -ne '.gitkeep')
    }
    if ($forbidden) {
        throw "PRIVACY GATE FAILED — forbidden local/private files in ${stageDir}: $($forbidden.FullName -join ', ')"
    }
}

New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

# 1. Windows self-contained single-file build (win-x64)
$winOut = Join-Path $OutDir "win-x64"
if (Test-Path $winOut) { Remove-Item $winOut -Recurse -Force }
Info "Publishing Sanctuary Server v$Version (win-x64)..."
dotnet publish $Csproj `
    -c Release -r win-x64 --self-contained true `
    -p:Version=$Version -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -o $winOut --nologo
if ($LASTEXITCODE -ne 0) { throw "win-x64 publish failed" }
Sanitize-Stage $winOut
Stage-WindowsEngines $winOut
Assert-CleanStage $winOut

# 2. Linux self-contained single-file build (linux-x64)
$linOut = Join-Path $OutDir "linux-x64"
if (Test-Path $linOut) { Remove-Item $linOut -Recurse -Force }
Info "Publishing Sanctuary Server v$Version (linux-x64)..."
dotnet publish $Csproj `
    -c Release -r linux-x64 --self-contained true `
    -p:Version=$Version -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -o $linOut --nologo
if ($LASTEXITCODE -ne 0) { throw "linux-x64 publish failed" }
Sanitize-Stage $linOut
Assert-CleanStage $linOut

# 3. Package Windows zip
$winZip = Join-Path $OutDir "SanctuaryServer-v$Version-win-x64.zip"
if (Test-Path $winZip) { Remove-Item $winZip -Force }
Info "Creating $winZip..."
Compress-Archive -Path "$winOut\*" -DestinationPath $winZip -CompressionLevel Optimal

# 4. Package Linux zip with recursive POSIX paths + Unix 0755 executable permissions on 'sanctuary-server'
$linZip = Join-Path $OutDir "SanctuaryServer-v$Version-linux-x64.zip"
if (Test-Path $linZip) { Remove-Item $linZip -Force }
Info "Creating $linZip (Unix 0755 executable mode)..."

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$linRootFull = (Resolve-Path $linOut).Path.TrimEnd('\','/') + [System.IO.Path]::DirectorySeparatorChar
$zip = [System.IO.Compression.ZipFile]::Open($linZip, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($f in Get-ChildItem -Path $linOut -File -Recurse) {
        $rel = $f.FullName.Substring($linRootFull.Length).Replace('\', '/')
        $entry = [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $f.FullName, $rel, [System.IO.Compression.CompressionLevel]::Optimal)
        $entry.ExternalAttributes = if ($rel -eq "sanctuary-server") { [int](0x81ED -shl 16) } else { [int](0x81A4 -shl 16) }
    }
} finally {
    $zip.Dispose()
}

# Stamp Central Directory 'version made by' host OS byte = 3 (Unix) so Linux unzip honors 0755 permissions
$zBytes = [System.IO.File]::ReadAllBytes($linZip)
$eocd = -1
for ($i = $zBytes.Length - 22; $i -ge [Math]::Max(0, $zBytes.Length - 65557); $i--) {
    if ($zBytes[$i] -eq 0x50 -and $zBytes[$i+1] -eq 0x4B -and $zBytes[$i+2] -eq 0x05 -and $zBytes[$i+3] -eq 0x06) {
        $eocd = $i; break
    }
}
if ($eocd -ge 0) {
    $cdEntries = [BitConverter]::ToUInt16($zBytes, $eocd + 10)
    $cdOffset  = [BitConverter]::ToUInt32($zBytes, $eocd + 16)
    $pos = [int]$cdOffset
    for ($n = 0; $n -lt $cdEntries -and $pos + 46 -le $eocd; $n++) {
        if ($zBytes[$pos] -eq 0x50 -and $zBytes[$pos+1] -eq 0x4B -and $zBytes[$pos+2] -eq 0x01 -and $zBytes[$pos+3] -eq 0x02) {
            $zBytes[$pos + 5] = 0x03  # Unix host OS
            $nameLen = [BitConverter]::ToUInt16($zBytes, $pos + 28)
            $extraLen = [BitConverter]::ToUInt16($zBytes, $pos + 30)
            $commentLen = [BitConverter]::ToUInt16($zBytes, $pos + 32)
            $pos += 46 + $nameLen + $extraLen + $commentLen
        } else { break }
    }
    [System.IO.File]::WriteAllBytes($linZip, $zBytes)
}

# 5. Build Windows Installer via Inno Setup 6 if available
$setupExe = Join-Path $OutDir "SanctuaryServer-Setup-v$Version-win-x64.exe"
if (Test-Path $setupExe) { Remove-Item $setupExe -Force }
$iscc = @(
    "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
    "C:\Program Files\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1

if ($iscc) {
    Info "Building Inno Setup Windows Installer via $iscc..."
    & $iscc "/DAppVersion=$Version" "/DStageDir=$winOut" "/DOutDir=$OutDir" (Join-Path $RepoRoot "installer\SanctuaryServer.iss")
    if ($LASTEXITCODE -ne 0) { throw "ISCC installer compilation failed" }
} else {
    Write-Warning "ISCC.exe not found; skipping Windows installer compilation."
}

# 6. Write SHA256SUMS.txt
$artifacts = @()
if (Test-Path $setupExe) { $artifacts += $setupExe }
$artifacts += @($winZip, $linZip)

$sums = foreach ($art in $artifacts) {
    $h = (Get-FileHash -Path $art -Algorithm SHA256).Hash.ToLowerInvariant()
    "$h  $(Split-Path -Leaf $art)"
}
$sumsPath = Join-Path $OutDir "SHA256SUMS.txt"
Set-Content -Path $sumsPath -Value $sums -Encoding ASCII

Ok "Published Sanctuary Server v$Version -> $OutDir"
Get-ChildItem $OutDir -File | Select-Object Name, Length | Format-Table -AutoSize
Get-Content $sumsPath

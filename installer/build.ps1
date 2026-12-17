<#
.SYNOPSIS
  Builds what a DCAutomate release carries: dist\DCAutomate.zip, dist\DCAutomate-Setup.exe,
  and the package once more under each former name (dist\DCAccelerate.zip, dist\DCForge.zip).

.DESCRIPTION
  1. Builds the add-in, its loader and the hand-overs for every supported
     Revit year (Release).
  2. Stages them under installer\stage:
       stage\DCAutomate\   version.txt, LICENSE.txt, THIRD-PARTY-NOTICES.txt, content\,
                           bin\R<year>\DCAutomate.<version>.dll     the add-in
                           bin\R<year>\DCAccelerate.<version>.dll   a hand-over (below)
                           bin\R<year>\DCForge.<version>.dll        a hand-over (below)
       stage\Addins\       <year>\DCAutomate.addin and
                           <year>\DCAutomate\DCAutomate.Loader.dll
  3. Zips stage\DCAutomate to dist\DCAutomate.zip - the package
     DCAutomate > Install Update downloads - and copies it to
     dist\DCAccelerate.zip and dist\DCForge.zip.
  4. Compiles installer\DCAutomate.iss with Inno Setup (ISCC.exe) into
     dist\DCAutomate-Setup.exe - the installer colleagues run once.

  THE NAMES BEFORE THIS ONE: the product was called DCForge up to v1.2 and
  DCAccelerate in v1.3. A copy installed under one of those names only sees
  releases that carry <name>.zip, and its loader only starts
  bin\R<year>\<name>.<version>.dll. So the package holds that small assembly
  for each name beside the add-in (src\DCAutomate.Handover: it starts the
  add-in next to it), and the release carries the same package under every
  name. See CLAUDE.md, "The names before this one".

  Steps 1-3 run on any OS with the .NET SDK (8 and 10) and PowerShell 7;
  step 4 needs Windows and Inno Setup 6 or newer.

.PARAMETER Years
  The Revit years to build. Defaults to every supported one.

.PARAMETER NoInstaller
  Stop after the zip (no Inno Setup needed).

.PARAMETER Iscc
  Path to ISCC.exe when it is not on PATH or in the default Inno Setup folder.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File installer\build.ps1
#>
[CmdletBinding()]
param(
    [int[]]$Years = @(2022, 2023, 2024, 2025, 2026, 2027),
    [switch]$NoInstaller,
    [string]$Iscc = ""
)

$ErrorActionPreference = "Stop"
$here = $PSScriptRoot
$root = Split-Path -Parent $here
$stage = Join-Path $here "stage"
$package = Join-Path $stage "DCAutomate"
$addins = Join-Path $stage "Addins"
$dist = Join-Path $root "dist"
# the names the product had before, newest first (Brand.FormerNames)
$formerNames = @("DCAccelerate", "DCForge")

# --- version -----------------------------------------------------------------
$verText = (Get-Content (Join-Path $root "version.txt") -Raw).Trim()
$appVersion = $verText.TrimStart("v", "V")
if (-not $appVersion) { throw "version.txt is empty" }
Write-Host "DCAutomate version: $appVersion"

# --- build and stage ---------------------------------------------------------
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Path $package -Force | Out-Null

foreach ($year in $Years) {
    foreach ($project in @("DCAutomate", "DCAutomate.Loader")) {
        Write-Host "Building $project for Revit $year"
        & dotnet build (Join-Path $root (Join-Path "src" $project)) -c Release "-p:RevitYear=$year" -v q -nologo
        if ($LASTEXITCODE -ne 0) { throw "Build failed: $project for Revit $year" }
    }

    $out = Join-Path $root (Join-Path "src" (Join-Path "DCAutomate" (Join-Path "bin" (Join-Path "R$year" "Release"))))
    $dll = Join-Path $out "DCAutomate.$appVersion.dll"
    if (-not (Test-Path $dll)) { throw "The build left no $dll" }
    $bin = Join-Path $package (Join-Path "bin" "R$year")
    New-Item -ItemType Directory -Path $bin -Force | Out-Null
    Copy-Item $dll $bin

    # beside it, what the loader of a copy installed under a former name starts
    foreach ($former in $formerNames) {
        Write-Host "Building DCAutomate.Handover ($former) for Revit $year"
        & dotnet build (Join-Path $root (Join-Path "src" "DCAutomate.Handover")) -c Release "-p:RevitYear=$year" "-p:FormerName=$former" -v q -nologo
        if ($LASTEXITCODE -ne 0) { throw "Build failed: DCAutomate.Handover ($former) for Revit $year" }
        $out = Join-Path $root (Join-Path "src" (Join-Path "DCAutomate.Handover" (Join-Path "bin" (Join-Path $former (Join-Path "R$year" "Release")))))
        $handover = Join-Path $out "$former.$appVersion.dll"
        if (-not (Test-Path $handover)) { throw "The build left no $handover" }
        Copy-Item $handover $bin
    }

    $out = Join-Path $root (Join-Path "src" (Join-Path "DCAutomate.Loader" (Join-Path "bin" (Join-Path "R$year" "Release"))))
    $loader = Join-Path $out "DCAutomate.Loader.dll"
    if (-not (Test-Path $loader)) { throw "The build left no $loader" }
    $yearDir = Join-Path $addins "$year"
    New-Item -ItemType Directory -Path (Join-Path $yearDir "DCAutomate") -Force | Out-Null
    Copy-Item (Join-Path $here "DCAutomate.addin") $yearDir
    Copy-Item $loader (Join-Path $yearDir "DCAutomate")
}

Copy-Item (Join-Path $root "content") (Join-Path $package "content") -Recurse
Copy-Item (Join-Path $root "version.txt") $package
Copy-Item (Join-Path $root "LICENSE") (Join-Path $package "LICENSE.txt")
Copy-Item (Join-Path $root "THIRD-PARTY-NOTICES.txt") $package
if (-not (Test-Path (Join-Path $package (Join-Path "content" "ribbon.json")))) { throw "content\ribbon.json did not make it into the package" }
Write-Host "Staged $package"

# --- the package Install Update downloads ----------------------------------------
New-Item -ItemType Directory -Path $dist -Force | Out-Null
$zip = Join-Path $dist "DCAutomate.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($package, $zip, [System.IO.Compression.CompressionLevel]::Optimal, $false)
Write-Host "Built $zip ($([math]::Round((Get-Item $zip).Length / 1MB, 1)) MB)"

# the same package under the names copies installed before the renames look for
foreach ($former in $formerNames) {
    $formerZip = Join-Path $dist "$former.zip"
    Copy-Item $zip $formerZip -Force
    Write-Host "Copied it to $formerZip"
}

if ($NoInstaller) { return }

# --- the installer -------------------------------------------------------------
if (-not $Iscc) {
    $cand = @(
        (Get-Command ISCC.exe -ErrorAction SilentlyContinue | ForEach-Object { $_.Source }),
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles(x86)}\Inno Setup 7\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 7\ISCC.exe",
        "$env:LOCALAPPDATA\Programs\Inno Setup 7\ISCC.exe"
    ) | Where-Object { $_ -and (Test-Path $_) }
    $Iscc = $cand | Select-Object -First 1
}
if (-not $Iscc) { throw "ISCC.exe (Inno Setup) not found. Install Inno Setup, pass -Iscc, or use -NoInstaller for the zip alone." }
& $Iscc "/DAppVersion=$appVersion" (Join-Path $here "DCAutomate.iss")
if ($LASTEXITCODE -ne 0) { throw "ISCC failed ($LASTEXITCODE)" }
$setup = Join-Path $dist "DCAutomate-Setup.exe"
if (-not (Test-Path $setup)) { throw "ISCC reported success but left no $setup" }
Write-Host "Built $setup ($([math]::Round((Get-Item $setup).Length / 1MB, 1)) MB)"

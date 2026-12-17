<#
.SYNOPSIS
  Builds what a DCAccelerate release carries: dist\DCAccelerate.zip, dist\DCAccelerate-Setup.exe
  and dist\DCForge.zip (the package once more, for copies installed as DCForge).

.DESCRIPTION
  1. Builds the add-in, its loader and the hand-over for every supported
     Revit year (Release).
  2. Stages them under installer\stage:
       stage\DCAccelerate\   version.txt, LICENSE.txt, THIRD-PARTY-NOTICES.txt, content\,
                             bin\R<year>\DCAccelerate.<version>.dll  the add-in
                             bin\R<year>\DCForge.<version>.dll       the hand-over (below)
       stage\Addins\         <year>\DCAccelerate.addin and
                             <year>\DCAccelerate\DCAccelerate.Loader.dll
  3. Zips stage\DCAccelerate to dist\DCAccelerate.zip - the package
     DCAccelerate > Install Update downloads - and copies it to
     dist\DCForge.zip.
  4. Compiles installer\DCAccelerate.iss with Inno Setup (ISCC.exe) into
     dist\DCAccelerate-Setup.exe - the installer colleagues run once.

  THE NAME BEFORE THIS ONE: up to v1.2 the product was called DCForge. A copy
  installed under that name only sees releases that carry DCForge.zip, and its
  loader only starts bin\R<year>\DCForge.<version>.dll. So the package holds
  that small assembly beside the add-in (src\DCAccelerate.Handover: it starts the
  add-in next to it), and the release carries the same package under both
  names. See CLAUDE.md, "The name before this one".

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
$package = Join-Path $stage "DCAccelerate"
$addins = Join-Path $stage "Addins"
$dist = Join-Path $root "dist"

# --- version -----------------------------------------------------------------
$verText = (Get-Content (Join-Path $root "version.txt") -Raw).Trim()
$appVersion = $verText.TrimStart("v", "V")
if (-not $appVersion) { throw "version.txt is empty" }
Write-Host "DCAccelerate version: $appVersion"

# --- build and stage ---------------------------------------------------------
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Path $package -Force | Out-Null

foreach ($year in $Years) {
    foreach ($project in @("DCAccelerate", "DCAccelerate.Loader", "DCAccelerate.Handover")) {
        Write-Host "Building $project for Revit $year"
        & dotnet build (Join-Path $root (Join-Path "src" $project)) -c Release "-p:RevitYear=$year" -v q -nologo
        if ($LASTEXITCODE -ne 0) { throw "Build failed: $project for Revit $year" }
    }

    $out = Join-Path $root (Join-Path "src" (Join-Path "DCAccelerate" (Join-Path "bin" (Join-Path "R$year" "Release"))))
    $dll = Join-Path $out "DCAccelerate.$appVersion.dll"
    if (-not (Test-Path $dll)) { throw "The build left no $dll" }
    $bin = Join-Path $package (Join-Path "bin" "R$year")
    New-Item -ItemType Directory -Path $bin -Force | Out-Null
    Copy-Item $dll $bin

    # beside it, what the loader of a copy installed as DCForge starts
    $out = Join-Path $root (Join-Path "src" (Join-Path "DCAccelerate.Handover" (Join-Path "bin" (Join-Path "R$year" "Release"))))
    $handover = Join-Path $out "DCForge.$appVersion.dll"
    if (-not (Test-Path $handover)) { throw "The build left no $handover" }
    Copy-Item $handover $bin

    $out = Join-Path $root (Join-Path "src" (Join-Path "DCAccelerate.Loader" (Join-Path "bin" (Join-Path "R$year" "Release"))))
    $loader = Join-Path $out "DCAccelerate.Loader.dll"
    if (-not (Test-Path $loader)) { throw "The build left no $loader" }
    $yearDir = Join-Path $addins "$year"
    New-Item -ItemType Directory -Path (Join-Path $yearDir "DCAccelerate") -Force | Out-Null
    Copy-Item (Join-Path $here "DCAccelerate.addin") $yearDir
    Copy-Item $loader (Join-Path $yearDir "DCAccelerate")
}

Copy-Item (Join-Path $root "content") (Join-Path $package "content") -Recurse
Copy-Item (Join-Path $root "version.txt") $package
Copy-Item (Join-Path $root "LICENSE") (Join-Path $package "LICENSE.txt")
Copy-Item (Join-Path $root "THIRD-PARTY-NOTICES.txt") $package
if (-not (Test-Path (Join-Path $package (Join-Path "content" "ribbon.json")))) { throw "content\ribbon.json did not make it into the package" }
Write-Host "Staged $package"

# --- the package Install Update downloads ----------------------------------------
New-Item -ItemType Directory -Path $dist -Force | Out-Null
$zip = Join-Path $dist "DCAccelerate.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($package, $zip, [System.IO.Compression.CompressionLevel]::Optimal, $false)
Write-Host "Built $zip ($([math]::Round((Get-Item $zip).Length / 1MB, 1)) MB)"

# the same package under the name copies installed as DCForge look for
$formerZip = Join-Path $dist "DCForge.zip"
Copy-Item $zip $formerZip -Force
Write-Host "Copied it to $formerZip"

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
& $Iscc "/DAppVersion=$appVersion" (Join-Path $here "DCAccelerate.iss")
if ($LASTEXITCODE -ne 0) { throw "ISCC failed ($LASTEXITCODE)" }
$setup = Join-Path $dist "DCAccelerate-Setup.exe"
if (-not (Test-Path $setup)) { throw "ISCC reported success but left no $setup" }
Write-Host "Built $setup ($([math]::Round((Get-Item $setup).Length / 1MB, 1)) MB)"

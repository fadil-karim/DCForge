<#
.SYNOPSIS
  Points one Revit at a local development build of DCAutomate - no setup, no
  loader. -Remove takes it back out.

.DESCRIPTION
  Builds src\DCAutomate for the given Revit year and writes
  %APPDATA%\Autodesk\Revit\Addins\<year>\DCAutomate.addin with the full path of
  the DLL that was just built. Revit then starts that build directly (class
  DCAutomate.Framework.App); the build finds its content\ folder in the
  repository. Rebuild with Revit closed - Revit keeps the DLL open.

  Revit asks whether to load an unsigned add-in each time the DLL has
  changed. That is expected for a development build; the installed DCAutomate
  avoids it by starting through its loader.

  -Remove deletes the development manifest again. When DCAutomate is also
  installed through its setup for that Revit (the loader is there), the
  setup's manifest is put back instead, so the installed version returns.

.PARAMETER Year
  The Revit year to build for and register with. Default 2025.

.PARAMETER Configuration
  Debug (default) or Release.

.PARAMETER NoBuild
  Register the build that is already there.

.PARAMETER Remove
  Take the development manifest out again.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\dev-install.ps1 -Year 2024
  powershell -ExecutionPolicy Bypass -File tools\dev-install.ps1 -Year 2024 -Remove
#>
[CmdletBinding()]
param(
    [int]$Year = 2025,
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Debug",
    [switch]$NoBuild,
    [switch]$Remove
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
if (-not $env:APPDATA) { throw "No APPDATA folder - this needs Windows." }

$addins = Join-Path $env:APPDATA "Autodesk\Revit\Addins\$Year"
$manifest = Join-Path $addins "DCAutomate.addin"
$installedLoader = Join-Path $addins "DCAutomate\DCAutomate.Loader.dll"

if ($Remove) {
    if (Test-Path $installedLoader) {
        Copy-Item (Join-Path $root "installer\DCAutomate.addin") $manifest -Force
        Write-Host "Revit $Year starts the installed DCAutomate again."
    }
    elseif (Test-Path $manifest) {
        Remove-Item $manifest -Force
        Write-Host "Removed $manifest"
    }
    else {
        Write-Host "Nothing to remove: Revit $Year has no DCAutomate.addin."
    }
    return
}

$version = (Get-Content (Join-Path $root "version.txt") -Raw).Trim().TrimStart("v", "V")
if (-not $NoBuild) {
    & dotnet build (Join-Path $root "src\DCAutomate") -c $Configuration "-p:RevitYear=$Year" -v q -nologo
    if ($LASTEXITCODE -ne 0) { throw "The build failed." }
}
$dll = Join-Path $root "src\DCAutomate\bin\R$Year\$Configuration\DCAutomate.$version.dll"
if (-not (Test-Path $dll)) { throw "There is no $dll - build first (leave out -NoBuild)." }

# the same manifest the setup installs, with the built DLL and the add-in's
# own class in place of the loader
[xml]$xml = Get-Content (Join-Path $root "installer\DCAutomate.addin") -Raw
$addin = $xml.RevitAddIns.AddIn
$addin.Assembly = [string]$dll
$addin.FullClassName = "DCAutomate.Framework.App"
New-Item -ItemType Directory -Path $addins -Force | Out-Null
$settings = New-Object System.Xml.XmlWriterSettings
$settings.Indent = $true
$settings.Encoding = New-Object System.Text.UTF8Encoding($false)
$writer = [System.Xml.XmlWriter]::Create($manifest, $settings)
try { $xml.Save($writer) } finally { $writer.Dispose() }

Write-Host "Revit $Year now starts $dll"
Write-Host "Start Revit; if it asks whether to load the add-in, choose Load Once or Always Load."
if (Test-Path $installedLoader) {
    Write-Host "The installed DCAutomate for Revit $Year is set aside until you run this with -Remove."
}
# a copy installed under a former name registers with Revit under the same add-in id
foreach ($former in @("DCAccelerate", "DCForge")) {
    $formerManifest = Join-Path $addins "$former.addin"
    if (Test-Path $formerManifest) {
        Write-Warning "Revit $Year also has $formerManifest (a copy installed as $former). Two manifests share one add-in id: run DCAutomate-Setup.exe once, or move that file away, before starting Revit."
    }
}

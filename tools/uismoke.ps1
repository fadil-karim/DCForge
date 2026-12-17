<#
.SYNOPSIS
  Loads every dialog of the built add-in on Windows, without Revit.

.DESCRIPTION
  Builds tests\DCAccelerate.UiSmoke and runs it against the build of each Revit
  year, on the runtime that year uses (.NET Framework 4.8 for 2022-2024,
  .NET 8 for 2025-2026, .NET 10 for 2027). The add-in has to be built first:
  installer\build.ps1 does, or
      dotnet build src\DCAccelerate -c Release -p:RevitYear=2024

  For every dialog it reports "ok", "not judged" (the dialog's own code ran
  during loading and needs its constructor or Revit - nothing can be said) or
  "FAILED" (the layout itself does not load). Only FAILED fails the script.

.PARAMETER Years
  The Revit years to check. Defaults to every supported one.

.PARAMETER Configuration
  The configuration the add-in was built in. Defaults to Release.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\uismoke.ps1 -Years 2024,2025
#>
[CmdletBinding()]
param(
    [int[]]$Years = @(2022, 2023, 2024, 2025, 2026, 2027),
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$appVersion = (Get-Content (Join-Path $root "version.txt") -Raw).Trim().TrimStart("v", "V")
if (-not $appVersion) { throw "version.txt is empty" }

$project = Join-Path $root (Join-Path "tests" "DCAccelerate.UiSmoke")
& dotnet build $project -c Release -v q -nologo
if ($LASTEXITCODE -ne 0) { throw "tests\DCAccelerate.UiSmoke does not build" }

$failed = 0
foreach ($year in $Years) {
    $runtime = if ($year -lt 2025) { "net48" } elseif ($year -lt 2027) { "net8.0-windows" } else { "net10.0-windows" }
    $exe = Join-Path $project (Join-Path "bin" (Join-Path "Release" (Join-Path $runtime "DCAccelerate.UiSmoke.exe")))
    $dll = Join-Path $root (Join-Path "src" (Join-Path "DCAccelerate" (Join-Path "bin" (Join-Path "R$year" (Join-Path $Configuration "DCAccelerate.$appVersion.dll")))))
    if (-not (Test-Path $dll)) { throw "Not built: $dll" }
    & $exe $dll
    if ($LASTEXITCODE -ne 0) {
        $failed++
        if ($env:GITHUB_ACTIONS -eq "true") { Write-Host "::error::Revit $year build: not every dialog loads (see the log of this step)" }
    }
}

if ($failed -gt 0) {
    Write-Host "$failed of $($Years.Count) builds have dialogs that do not load"
    exit 1
}
Write-Host "Every dialog loads in all $($Years.Count) builds"
exit 0

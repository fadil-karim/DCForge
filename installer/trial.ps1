<#
.SYNOPSIS
  Tries dist\DCAccelerate-Setup.exe out for real: installs it, checks what it put
  where, reinstalls it twice, then uninstalls it and checks nothing is left.

.DESCRIPTION
  Made for the build server (.github/workflows), where the user profile is
  thrown away afterwards. It refuses to run anywhere else unless -Force is
  given, because the uninstall at the end removes EVERY DCAccelerate version of
  the current user and takes DCAccelerate out of every Revit.

  What it proves:
    1. A silent install puts the version in %APPDATA%\DCAccelerate\versions\v<version>,
       points current.txt at it and gives every Revit year its manifest and
       loader.
    2. A reinstall while a Revit session has that version loaded leaves the
       loaded files alone and lands in a folder of its own.
    3. A reinstall with nothing loaded simply replaces the version.
    4. A loader that is already installed is not replaced by one of the same
       version (Revit would ask again about a DLL it does not know).
    5. The uninstall removes all of it.

.PARAMETER Force
  Run outside the build server, on a machine where losing the installed
  DCAccelerate versions is fine.

.PARAMETER Years
  The Revit years the setup was built for. Defaults to every supported one.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File installer\trial.ps1 -Force
#>
[CmdletBinding()]
param(
    [switch]$Force,
    [int[]]$Years = @(2022, 2023, 2024, 2025, 2026, 2027)
)

$ErrorActionPreference = "Stop"
$here = $PSScriptRoot
$repo = Split-Path -Parent $here
$onServer = ($env:GITHUB_ACTIONS -eq "true")

if (-not $onServer -and -not $Force) {
    throw "This installs and then UNINSTALLS DCAccelerate for the current user. It is meant for the build server; pass -Force to run it here."
}
if (-not $env:APPDATA) { throw "No APPDATA folder - this needs Windows." }

$setup = Join-Path $repo "dist\DCAccelerate-Setup.exe"
if (-not (Test-Path $setup)) { throw "No $setup - run installer\build.ps1 first." }

$tag = (Get-Content (Join-Path $repo "version.txt") -Raw).Trim()
$number = $tag.TrimStart("v", "V")
$root = Join-Path $env:APPDATA "DCAccelerate"
$versions = Join-Path $root "versions"
$pointerPath = Join-Path $root "current.txt"
$addinsRoot = Join-Path $env:APPDATA "Autodesk\Revit\Addins"
$logDir = Join-Path ([System.IO.Path]::GetTempPath()) "dcaccelerate-trial"
New-Item -ItemType Directory -Path $logDir -Force | Out-Null

if ((Test-Path $root) -and -not $Force) {
    throw "$root exists already - DCAccelerate is installed for this user. The trial would remove it; pass -Force if that is fine."
}

$script:failures = 0

function Fail([string]$message) {
    $script:failures++
    if ($onServer) { Write-Host "::error title=Installer trial::$message" }
    else { Write-Host "  FAILED  $message" -ForegroundColor Red }
}

function Check([bool]$condition, [string]$message) {
    if ($condition) { Write-Host "  ok      $message" } else { Fail $message }
}

function Step([string]$title) {
    Write-Host ""
    Write-Host "== $title"
}

function Invoke-Setup([string]$name) {
    $log = Join-Path $logDir "$name.log"
    $p = Start-Process -FilePath $setup -ArgumentList @("/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/LOG=`"$log`"") -Wait -PassThru
    if ($p.ExitCode -ne 0) {
        if (Test-Path $log) { Get-Content $log -Tail 80 | ForEach-Object { Write-Host "    $_" } }
        Fail "the setup ended with exit code $($p.ExitCode) ($name)"
        throw "The setup failed; nothing further can be checked."
    }
    return $log
}

function Pointer() {
    if (-not (Test-Path $pointerPath)) { return "" }
    $first = Get-Content $pointerPath -TotalCount 1
    if ($null -eq $first) { return "" }
    return ([string]$first).Trim()
}

function Test-VersionFolder([string]$folder) {
    $dir = Join-Path $versions $folder
    Check (Test-Path (Join-Path $dir "content\ribbon.json")) "$folder carries content\ribbon.json"
    Check (Test-Path (Join-Path $dir "content\icons")) "$folder carries the icons"
    Check (Test-Path (Join-Path $dir "LICENSE.txt")) "$folder carries LICENSE.txt"
    Check (Test-Path (Join-Path $dir "THIRD-PARTY-NOTICES.txt")) "$folder carries THIRD-PARTY-NOTICES.txt"
    $versionFile = Join-Path $dir "version.txt"
    $said = ""
    if (Test-Path $versionFile) { $said = (Get-Content $versionFile -Raw).Trim() }
    Check ($said -eq $tag) "$folder\version.txt says $tag (it says '$said')"
    foreach ($year in $Years) {
        Check (Test-Path (Join-Path $dir "bin\R$year\DCAccelerate.$number.dll")) "$folder carries the Revit $year build"
    }
}

function Test-RevitSide() {
    foreach ($year in $Years) {
        $manifest = Join-Path $addinsRoot "$year\DCAccelerate.addin"
        if (-not (Test-Path $manifest)) { Fail "Revit $year has no DCAccelerate.addin"; continue }
        [xml]$xml = Get-Content $manifest -Raw
        $addin = $xml.RevitAddIns.AddIn
        $assembly = Join-Path (Split-Path -Parent $manifest) ([string]$addin.Assembly)
        Check (Test-Path $assembly) "Revit $($year): the manifest's assembly is in place ($($addin.Assembly))"
        Check ([string]$addin.FullClassName -eq "DCAccelerate.Loader.Startup") "Revit $($year): the manifest starts the loader"
    }
}

function Loader([int]$year) {
    return (Join-Path $addinsRoot "$year\DCAccelerate\DCAccelerate.Loader.dll")
}

Write-Host "Trying $setup ($tag)"

# --- 1. a first install -----------------------------------------------------------
Step "First install"
Invoke-Setup "1-first" | Out-Null
Check ((Pointer) -eq $tag) "current.txt names $tag (it names '$(Pointer)')"
Test-VersionFolder $tag
Test-RevitSide
Check (Test-Path (Join-Path $root "unins000.exe")) "the uninstaller is in place"

# --- 2. a reinstall beside a version Revit has loaded ----------------------------------
Step "Reinstall while the version is loaded"
# mark every installed loader: a setup that replaced it would lose the mark
$marks = @{}
foreach ($year in $Years) {
    $loader = Loader $year
    if (Test-Path $loader) {
        Add-Content -LiteralPath $loader -Value "kept" -Encoding Ascii
        $marks[$year] = (Get-FileHash -LiteralPath $loader -Algorithm SHA256).Hash
    }
}
# what a Revit session does to the version it runs: it keeps its DLL open
$loaded = Join-Path $versions "$tag\bin\R$($Years[0])\DCAccelerate.$number.dll"
$before = (Get-FileHash -LiteralPath $loaded -Algorithm SHA256).Hash
$held = [System.IO.File]::Open($loaded, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
try {
    Invoke-Setup "2-beside" | Out-Null
    $beside = Pointer
    Check ($beside -like "${tag}_*") "the reinstall got a folder of its own (current.txt names '$beside')"
    if ($beside -like "${tag}_*") { Test-VersionFolder $beside }
    Check (Test-Path (Join-Path $versions "$tag\content\ribbon.json")) "the loaded version is still complete"
}
finally {
    $held.Dispose()
}
Check ((Get-FileHash -LiteralPath $loaded -Algorithm SHA256).Hash -eq $before) "the loaded DLL was not touched"
foreach ($year in $Years) {
    if ($marks.ContainsKey($year)) {
        Check ((Get-FileHash -LiteralPath (Loader $year) -Algorithm SHA256).Hash -eq $marks[$year]) "Revit $($year): a loader of the same version was left alone"
    }
}

# --- 3. a reinstall with nothing loaded --------------------------------------------
Step "Reinstall with nothing loaded"
Invoke-Setup "3-replace" | Out-Null
Check ((Pointer) -eq $tag) "current.txt names $tag again (it names '$(Pointer)')"
Test-VersionFolder $tag
Test-RevitSide
$aside = @(Get-ChildItem -LiteralPath $versions -Force -Directory | Where-Object { $_.Name.StartsWith(".__") })
Check ($aside.Count -eq 0) "nothing is left of the replaced copy ($(($aside | ForEach-Object { $_.Name }) -join ', '))"

# --- 4. uninstall ---------------------------------------------------------------
Step "Uninstall"
$uninstaller = Join-Path $root "unins000.exe"
if (Test-Path $uninstaller) {
    Start-Process -FilePath $uninstaller -ArgumentList @("/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART") -Wait | Out-Null
    # the uninstaller hands over to a copy of itself and returns at once
    $deadline = (Get-Date).AddSeconds(120)
    while ((Test-Path $root) -and ((Get-Date) -lt $deadline)) { Start-Sleep -Milliseconds 500 }
    Check (-not (Test-Path $root)) "nothing is left under $root"
    foreach ($year in $Years) {
        Check (-not (Test-Path (Join-Path $addinsRoot "$year\DCAccelerate.addin"))) "Revit $year no longer has DCAccelerate.addin"
        Check (-not (Test-Path (Join-Path $addinsRoot "$year\DCAccelerate"))) "Revit $year no longer has the loader"
    }
}
else {
    Fail "there is no uninstaller to try"
}

Write-Host ""
if ($script:failures -gt 0) {
    Write-Host "Installer trial: $($script:failures) check(s) FAILED. Setup logs: $logDir"
    exit 1
}
Write-Host "Installer trial: every check passed."

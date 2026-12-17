<#
.SYNOPSIS
  Tries dist\DCAccelerate-Setup.exe out for real: installs it, checks what it put
  where, reinstalls it twice, then uninstalls it and checks nothing is left.
  Given the last setup that was called DCForge, it starts from a machine that
  has that installed and follows it over to DCAccelerate both ways.

.DESCRIPTION
  Made for the build server (.github/workflows), where the user profile is
  thrown away afterwards. It refuses to run anywhere else unless -Force is
  given, because the uninstall at the end removes EVERY DCAccelerate version of
  the current user and takes DCAccelerate out of every Revit - and a copy
  installed as DCForge goes with it.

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

  And with -FormerSetup (the name before this one - up to v1.2 the product
  was called DCForge):
    A. DCForge's own Install Update - the code of the installed DCForge, run
       from here - takes dist\DCForge.zip, and DCForge's installed loader
       then starts the new version in every Revit year: the small assembly
       under DCForge's name that hands over to the DCAccelerate build beside it.
    B. The DCAccelerate setup, run over that, takes DCForge out of every Revit
       and off the machine, even while a Revit session still has DCForge
       loaded: what that session holds on to stays untouched and goes with
       the next setup run. Windows lists one product, DCAccelerate.

.PARAMETER Force
  Run outside the build server, on a machine where losing the installed
  DCAccelerate versions (and a copy installed as DCForge) is fine.

.PARAMETER Years
  The Revit years the setup was built for. Defaults to every supported one.

.PARAMETER FormerSetup
  Path of DCForge-Setup.exe from the v1.2 release, the last one under that
  name. The build server fetches it (see the workflows); without it the
  trial starts from a clean machine and parts A and B are left out.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File installer\trial.ps1 -Force
#>
[CmdletBinding()]
param(
    [switch]$Force,
    [int[]]$Years = @(2022, 2023, 2024, 2025, 2026, 2027),
    [string]$FormerSetup = ""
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

# the name before this one: what a copy installed as DCForge has
$formerTag = "v1.2"
$formerNumber = "1.2"
$formerSha256 = "4011371738839280E83A7FF03DA4AF9BC5D951D620F018BCC6EB12CCCAA236E9"   # DCForge-Setup.exe of the v1.2 release
$formerRoot = Join-Path $env:APPDATA "DCForge"
$formerVersions = Join-Path $formerRoot "versions"
$formerPointer = Join-Path $formerRoot "current.txt"
$uninstallKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{796E7EF6-0592-498B-A9AD-FC7AF0369A89}_is1"

if ((Test-Path $root) -and -not $Force) {
    throw "$root exists already - DCAccelerate is installed for this user. The trial would remove it; pass -Force if that is fine."
}
if ((Test-Path $formerRoot) -and -not $Force) {
    throw "$formerRoot exists already - DCForge is installed for this user. The trial would remove it; pass -Force if that is fine."
}
if ($FormerSetup) {
    if (-not (Test-Path $FormerSetup)) { throw "No $FormerSetup - the last setup that was called DCForge was not fetched." }
    $FormerSetup = (Resolve-Path -LiteralPath $FormerSetup).Path
    $got = (Get-FileHash -LiteralPath $FormerSetup -Algorithm SHA256).Hash
    if ($got -ne $formerSha256) { throw "$FormerSetup is not the DCForge-Setup.exe of the $formerTag release (SHA-256 $got)." }
    $formerPackage = Join-Path $repo "dist\DCForge.zip"
    if (-not (Test-Path $formerPackage)) { throw "No $formerPackage - run installer\build.ps1 first." }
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

function Invoke-Setup([string]$name, [string]$exe = $setup) {
    $log = Join-Path $logDir "$name.log"
    $p = Start-Process -FilePath $exe -ArgumentList @("/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/LOG=`"$log`"") -Wait -PassThru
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
        Check (Test-Path (Join-Path $dir "bin\R$year\DCForge.$number.dll")) "$folder carries the Revit $year hand-over for copies installed as DCForge"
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

function FormerLoader([int]$year) {
    return (Join-Path $addinsRoot "$year\DCForge\DCForge.Loader.dll")
}

function FormerPointer() {
    if (-not (Test-Path $formerPointer)) { return "" }
    $first = Get-Content $formerPointer -TotalCount 1
    if ($null -eq $first) { return "" }
    return ([string]$first).Trim()
}

# An installed DLL's code, without holding its file: loaded from the bytes,
# so the setup can still replace or remove the file afterwards.
function Get-Code([string]$path) {
    return [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($path))
}

function Uninstall-Entry() {
    return (Get-ItemProperty -LiteralPath $uninstallKey -ErrorAction SilentlyContinue)
}

Write-Host "Trying $setup ($tag)"
$heldFormer = @()

if ($FormerSetup) {
    # --- A. from a copy installed as DCForge, by its own Install Update ---------------
    Step "A machine with DCForge $formerTag"
    Invoke-Setup "0-dcforge" $FormerSetup | Out-Null
    Check ((FormerPointer) -eq $formerTag) "DCForge's current.txt names $formerTag (it names '$(FormerPointer)')"
    foreach ($year in $Years) {
        Check (Test-Path (Join-Path $formerVersions "$formerTag\bin\R$year\DCForge.$formerNumber.dll")) "DCForge $formerTag has its Revit $year build"
        Check (Test-Path (Join-Path $addinsRoot "$year\DCForge.addin")) "Revit $year has DCForge.addin"
        Check (Test-Path (FormerLoader $year)) "Revit $year has DCForge's loader"
    }
    $entry = Uninstall-Entry
    Check ($null -ne $entry -and [string]$entry.DisplayName -like "DCForge*") "Windows lists DCForge ('$([string]$entry.DisplayName)')"
    if ($script:failures -gt 0) { throw "The DCForge setup did not leave what a DCForge install has; nothing further can be checked." }

    Step "DCForge's own Install Update takes this release"
    # the updater of the installed DCForge, as its Install Update button runs it
    $codeYear = @($Years | Where-Object { $_ -ge 2025 })[0]
    if ($null -eq $codeYear) { throw "Parts A and B need a build for Revit 2025 or later: its code runs in this PowerShell." }
    $formerAddin = Get-Code (Join-Path $formerVersions "$formerTag\bin\R$codeYear\DCForge.$formerNumber.dll")
    $updater = $formerAddin.GetType("DCForge.Lib.Updater", $true)
    $download = Join-Path $logDir "DCForge.zip"                 # it deletes the zip it installed
    Copy-Item -LiteralPath $formerPackage -Destination $download -Force
    $packageInfo = $updater.GetMethod("InspectPackage").Invoke($null, @([string]$download))
    Check ($null -ne $packageInfo -and [string]$packageInfo.Version -eq $tag) "DCForge recognises the package as $tag"
    $deployed = $updater.GetMethod("DeployZip").Invoke($null, @([string]$download, $null))
    $deployedRoot = [string]$deployed.Root
    Check ([string]$deployed.Version -eq $tag) "DCForge installed $tag (it says '$([string]$deployed.Version)')"
    Check ($deployedRoot -eq (Join-Path $formerVersions $tag)) "into its own versions folder ($deployedRoot)"
    Check ((FormerPointer) -eq $tag) "DCForge's current.txt names $tag (it names '$(FormerPointer)')"
    Check (-not (Test-Path $root)) "nothing was put under $root on the side"

    # what DCForge's Install Update then asks to take over the running session
    $switchTo = [string]$updater.GetMethod("FindAssembly").Invoke($null, @($deployedRoot, [string]$codeYear))
    Check ($switchTo -eq (Join-Path $deployedRoot "bin\R$codeYear\DCForge.$number.dll")) "DCForge's Install Update finds the hand-over ($switchTo)"

    # what DCForge's installed loader starts at the next Revit start
    $locator = (Get-Code (FormerLoader $codeYear)).GetType("DCForge.Loader.Locator", $true)
    $candidates = $locator.GetMethod("Candidates")
    foreach ($year in $Years) {
        $found = @($candidates.Invoke($null, @([string]$formerRoot, [string]$year)))
        $handover = Join-Path $deployedRoot "bin\R$year\DCForge.$number.dll"
        Check ($found.Count -ge 1 -and [string]$found[0] -eq $handover) "Revit $($year): DCForge's loader starts the hand-over of $tag ($([string]$found[0]))"
        Check ($found.Count -ge 2 -and [string]$found[1] -eq (Join-Path $formerVersions "$formerTag\bin\R$year\DCForge.$formerNumber.dll")) "Revit $($year): and has DCForge $formerTag to fall back on"
        Check (Test-Path (Join-Path $deployedRoot "bin\R$year\DCAccelerate.$number.dll")) "Revit $($year): the DCAccelerate build it hands over to lies beside it"
    }

    # --- B. the DCAccelerate setup over it, while a Revit session still runs DCForge -------
    # what that session keeps open: DCForge's loader and the version it runs
    foreach ($path in @((FormerLoader $Years[0]), (Join-Path $formerVersions "$formerTag\bin\R$($Years[0])\DCForge.$formerNumber.dll"))) {
        $heldFormer += [pscustomobject]@{
            Path   = $path
            Hash   = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
            Stream = [System.IO.File]::Open($path, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
        }
    }
}

# --- 1. a first install -----------------------------------------------------------
Step "First install"
try {
    Invoke-Setup "1-first" | Out-Null
}
catch {
    foreach ($held in $heldFormer) { $held.Stream.Dispose() }
    throw
}
Check ((Pointer) -eq $tag) "current.txt names $tag (it names '$(Pointer)')"
Test-VersionFolder $tag
Test-RevitSide
Check (Test-Path (Join-Path $root "unins000.exe")) "the uninstaller is in place"

if ($FormerSetup) {
    Step "DCForge has made way"
    foreach ($year in $Years) {
        Check (-not (Test-Path (Join-Path $addinsRoot "$year\DCForge.addin"))) "Revit $year no longer has DCForge.addin"
    }
    # everything nobody holds is gone ...
    foreach ($year in ($Years | Select-Object -Skip 1)) {
        Check (-not (Test-Path (Join-Path $addinsRoot "$year\DCForge"))) "Revit $year no longer has DCForge's loader"
    }
    Check (-not (Test-Path (Join-Path $formerVersions $tag))) "the version DCForge's Install Update had put in its folder is gone"
    Check (-not (Test-Path $formerPointer)) "DCForge's current.txt is gone"
    Check (-not (Test-Path (Join-Path $formerRoot "unins000.exe"))) "DCForge's uninstaller is gone"
    # ... and what the running session holds is as it was
    foreach ($held in $heldFormer) {
        $held.Stream.Dispose()
        Check ((Test-Path $held.Path) -and (Get-FileHash -LiteralPath $held.Path -Algorithm SHA256).Hash -eq $held.Hash) "left alone while in use: $($held.Path)"
    }
    $entry = Uninstall-Entry
    Check ($null -ne $entry -and [string]$entry.DisplayName -eq "DCAccelerate v$number (Revit add-in)") "Windows lists DCAccelerate v$number in DCForge's place ('$([string]$entry.DisplayName)')"
    Check ($null -ne $entry -and ([string]$entry.InstallLocation).TrimEnd("\") -eq $root) "installed in $root ('$([string]$entry.InstallLocation)')"
}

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
if ($FormerSetup) {
    # the Revit session that had DCForge loaded is gone: so is the rest of DCForge
    Check (-not (Test-Path $formerRoot)) "nothing is left under $formerRoot"
    foreach ($year in $Years) {
        Check (-not (Test-Path (Join-Path $addinsRoot "$year\DCForge"))) "Revit $year no longer has DCForge's loader"
        Check (-not (Test-Path (Join-Path $addinsRoot "$year\DCForge.addin"))) "Revit $year still has no DCForge.addin"
    }
}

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
    Check (-not (Test-Path $formerRoot)) "nothing is left under $formerRoot"
    Check ($null -eq (Uninstall-Entry)) "Windows no longer lists the product"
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

<#
.SYNOPSIS
  Tries dist\DCAutomate-Setup.exe out for real: installs it, checks what it put
  where, reinstalls it twice, then uninstalls it and checks nothing is left.
  Given the last setup of a former name, it starts from a machine that has
  that installed and follows it over to DCAutomate both ways.

.DESCRIPTION
  Made for the build server (.github/workflows), where the user profile is
  thrown away afterwards. It refuses to run anywhere else unless -Force is
  given, because the uninstall at the end removes EVERY DCAutomate version of
  the current user and takes DCAutomate out of every Revit - and a copy
  installed under a former name goes with it.

  What it proves:
    1. A silent install puts the version in %APPDATA%\DCAutomate\versions\v<version>,
       points current.txt at it and gives every Revit year its manifest and
       loader.
    2. A reinstall while a Revit session has that version loaded leaves the
       loaded files alone and lands in a folder of its own.
    3. A reinstall with nothing loaded simply replaces the version.
    4. A loader that is already installed is not replaced by one of the same
       version (Revit would ask again about a DLL it does not know).
    5. The uninstall removes all of it.

  And with -FormerSetup (the names before this one - the product was called
  DCForge up to v1.2 and DCAccelerate in v1.3; "the former name" below is the
  one whose setup is given):
    A. The former name's own Install Update - the code of the installed
       copy, run from here - takes the package under the name it looks for
       (dist\DCForge.zip, dist\DCAccelerate.zip), and its installed loader
       then starts the new version in every Revit year: the small assembly
       under the former name that hands over to the DCAutomate build beside
       it. DCAutomate, running from the former name's folder from then on,
       updates itself there once more.
    B. The DCAutomate setup, run over that, takes the former name out of
       every Revit and off the machine, even while a Revit session still has
       it loaded: what that session holds on to stays untouched and goes
       with the next setup run. Windows lists one product, DCAutomate.

  With -Via as well, the installed copy first takes a release in between
  with its own Install Update, and it is that version's code that then takes
  this release: DCForge v1.2 that became DCAccelerate v1.3 without ever
  leaving DCForge's folder.

.PARAMETER Force
  Run outside the build server, on a machine where losing the installed
  DCAutomate versions (and a copy installed under a former name) is fine.

.PARAMETER Years
  The Revit years the setup was built for. Defaults to every supported one.

.PARAMETER FormerSetup
  Path of the last setup of a former name: DCForge-Setup.exe from the v1.2
  release or DCAccelerate-Setup.exe from the v1.3 release. The build server
  fetches them (see the workflows); which one it is is read from the file
  itself. Without it the trial starts from a clean machine and parts A and B
  are left out.

.PARAMETER Via
  Path of the package of a release in between (DCAccelerate.zip or
  DCForge.zip from the v1.3 release - they are the same file) for the copy
  -FormerSetup installs to take first.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File installer\trial.ps1 -Force
#>
[CmdletBinding()]
param(
    [switch]$Force,
    [int[]]$Years = @(2022, 2023, 2024, 2025, 2026, 2027),
    [string]$FormerSetup = "",
    [string]$Via = ""
)

$ErrorActionPreference = "Stop"
$here = $PSScriptRoot
$repo = Split-Path -Parent $here
$onServer = ($env:GITHUB_ACTIONS -eq "true")

if (-not $onServer -and -not $Force) {
    throw "This installs and then UNINSTALLS DCAutomate for the current user. It is meant for the build server; pass -Force to run it here."
}
if (-not $env:APPDATA) { throw "No APPDATA folder - this needs Windows." }

$setup = Join-Path $repo "dist\DCAutomate-Setup.exe"
if (-not (Test-Path $setup)) { throw "No $setup - run installer\build.ps1 first." }

$tag = (Get-Content (Join-Path $repo "version.txt") -Raw).Trim()
$number = $tag.TrimStart("v", "V")
$root = Join-Path $env:APPDATA "DCAutomate"
$versions = Join-Path $root "versions"
$pointerPath = Join-Path $root "current.txt"
$addinsRoot = Join-Path $env:APPDATA "Autodesk\Revit\Addins"
$logDir = Join-Path ([System.IO.Path]::GetTempPath()) "dcautomate-trial"
New-Item -ItemType Directory -Path $logDir -Force | Out-Null

# the names before this one, each by the last setup that carried it
$formerSetups = @(
    [pscustomobject]@{ Name = "DCAccelerate"; Tag = "v1.3"; Sha256 = "DAFD286B87D4755E2315C2E255D1270C8CC178B5AD9172749B997A54F5B9EA17" },
    [pscustomobject]@{ Name = "DCForge"; Tag = "v1.2"; Sha256 = "4011371738839280E83A7FF03DA4AF9BC5D951D620F018BCC6EB12CCCAA236E9" }
)
# releases in between that a copy may have taken with its own Install Update:
# the package, and the name the product had in it
$viaPackages = @(
    [pscustomobject]@{ Name = "DCAccelerate"; Tag = "v1.3"; Sha256 = "1D178266BB155AAA88667EE2F214453C0CCFAD88AB34B92DD15E5952DB6317A9" }
)
$uninstallKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{796E7EF6-0592-498B-A9AD-FC7AF0369A89}_is1"

if ((Test-Path $root) -and -not $Force) {
    throw "$root exists already - DCAutomate is installed for this user. The trial would remove it; pass -Force if that is fine."
}
foreach ($known in $formerSetups) {
    $knownRoot = Join-Path $env:APPDATA $known.Name
    if ((Test-Path $knownRoot) -and -not $Force) {
        throw "$knownRoot exists already - $($known.Name) is installed for this user. The trial would remove it; pass -Force if that is fine."
    }
}

# the former name this run starts from: $former and what a copy installed under it has
$former = ""
$formerRoot = ""
if ($FormerSetup) {
    if (-not (Test-Path $FormerSetup)) { throw "No $FormerSetup - the last setup of the former name was not fetched." }
    $FormerSetup = (Resolve-Path -LiteralPath $FormerSetup).Path
    $got = (Get-FileHash -LiteralPath $FormerSetup -Algorithm SHA256).Hash
    $known = @($formerSetups | Where-Object { $_.Sha256 -eq $got })[0]
    if ($null -eq $known) { throw "$FormerSetup is not the last setup of a former name (SHA-256 $got)." }
    $former = $known.Name
    $formerTag = $known.Tag
    $formerNumber = $formerTag.TrimStart("v", "V")
    $formerRoot = Join-Path $env:APPDATA $former
    $formerVersions = Join-Path $formerRoot "versions"
    $formerPointer = Join-Path $formerRoot "current.txt"
    foreach ($name in @($formerSetups | ForEach-Object { $_.Name }) + @("DCAutomate")) {
        $carried = Join-Path $repo "dist\$name.zip"
        if (-not (Test-Path $carried)) { throw "No $carried - run installer\build.ps1 first." }
    }
}
$viaTag = ""
if ($Via) {
    if (-not $FormerSetup) { throw "-Via needs -FormerSetup: the copy that takes the release in between." }
    if (-not (Test-Path $Via)) { throw "No $Via - the package of the release in between was not fetched." }
    $Via = (Resolve-Path -LiteralPath $Via).Path
    $got = (Get-FileHash -LiteralPath $Via -Algorithm SHA256).Hash
    $known = @($viaPackages | Where-Object { $_.Sha256 -eq $got })[0]
    if ($null -eq $known) { throw "$Via is not the package of a release in between (SHA-256 $got)." }
    $viaName = $known.Name
    $viaTag = $known.Tag
    $viaNumber = $viaTag.TrimStart("v", "V")
    if ([version]$viaNumber -le [version]$formerNumber) { throw "$former $formerTag cannot update to $viaTag, which is not newer." }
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
        Check (Test-Path (Join-Path $dir "bin\R$year\DCAutomate.$number.dll")) "$folder carries the Revit $year build"
        foreach ($known in $formerSetups) {
            Check (Test-Path (Join-Path $dir "bin\R$year\$($known.Name).$number.dll")) "$folder carries the Revit $year hand-over for copies installed as $($known.Name)"
        }
    }
}

function Test-RevitSide() {
    foreach ($year in $Years) {
        $manifest = Join-Path $addinsRoot "$year\DCAutomate.addin"
        if (-not (Test-Path $manifest)) { Fail "Revit $year has no DCAutomate.addin"; continue }
        [xml]$xml = Get-Content $manifest -Raw
        $addin = $xml.RevitAddIns.AddIn
        $assembly = Join-Path (Split-Path -Parent $manifest) ([string]$addin.Assembly)
        Check (Test-Path $assembly) "Revit $($year): the manifest's assembly is in place ($($addin.Assembly))"
        Check ([string]$addin.FullClassName -eq "DCAutomate.Loader.Startup") "Revit $($year): the manifest starts the loader"
    }
}

function Loader([int]$year) {
    return (Join-Path $addinsRoot "$year\DCAutomate\DCAutomate.Loader.dll")
}

function FormerLoader([int]$year) {
    return (Join-Path $addinsRoot "$year\$former\$former.Loader.dll")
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

# The updater of an installed copy, as its Install Update button runs it:
# the code of the version in $versionRoot, told - as the add-in tells it when
# it starts - where it runs from. $name is what the product was called in
# that version (its file and its namespace).
function Get-Updater([string]$versionRoot, [string]$name, [string]$versionNumber, [int]$year) {
    $addin = Get-Code (Join-Path $versionRoot "bin\R$year\$name.$versionNumber.dll")
    $updater = $addin.GetType("$name.Lib.Updater", $true)
    $runningFrom = $updater.GetMethod("RunningFrom")
    if ($null -ne $runningFrom) { $runningFrom.Invoke($null, @([string]$versionRoot)) | Out-Null }
    return $updater
}

# Install Update itself: the package as downloaded (the updater deletes the
# zip it installed, so it gets a copy), into the folder that updater chooses.
# Versions that know the Revit year they run in refuse a package their loader
# could not start there.
function Invoke-Update($updater, [string]$package, [int]$year) {
    $download = Join-Path $logDir (Split-Path -Leaf $package)
    Copy-Item -LiteralPath $package -Destination $download -Force
    $deploy = $updater.GetMethod("DeployZip")
    $arguments = @([string]$download, $null)
    if ($deploy.GetParameters().Count -ge 3) { $arguments += [string]$year }
    return $deploy.Invoke($null, $arguments)
}

$start = "a clean machine"
if ($FormerSetup) { $start = "$former $formerTag" }
if ($Via) { $start = "$start that took $viaTag" }
Write-Host "Trying $setup ($tag), starting from $start"
$heldFormer = @()

if ($FormerSetup) {
    # --- A. from a copy installed under the former name, by its own Install Update ----
    Step "A machine with $former $formerTag"
    Invoke-Setup "0-$former" $FormerSetup | Out-Null
    Check ((FormerPointer) -eq $formerTag) "$former's current.txt names $formerTag (it names '$(FormerPointer)')"
    foreach ($year in $Years) {
        Check (Test-Path (Join-Path $formerVersions "$formerTag\bin\R$year\$former.$formerNumber.dll")) "$former $formerTag has its Revit $year build"
        Check (Test-Path (Join-Path $addinsRoot "$year\$former.addin")) "Revit $year has $former.addin"
        Check (Test-Path (FormerLoader $year)) "Revit $year has $former's loader"
    }
    $entry = Uninstall-Entry
    Check ($null -ne $entry -and [string]$entry.DisplayName -like "$former*") "Windows lists $former ('$([string]$entry.DisplayName)')"
    if ($script:failures -gt 0) { throw "The $former setup did not leave what a $former install has; nothing further can be checked." }

    $codeYear = @($Years | Where-Object { $_ -ge 2025 })[0]
    if ($null -eq $codeYear) { throw "Parts A and B need a build for Revit 2025 or later: its code runs in this PowerShell." }
    # the copy whose Install Update runs next: what it is called, and where it lies
    $runningName = $former
    $runningTag = $formerTag
    $runningRoot = Join-Path $formerVersions $formerTag
    # the versions the former name's loader can still fall back on, newest first
    $behind = @((Join-Path $formerVersions "$formerTag\bin\R{0}\$former.$formerNumber.dll"))

    if ($Via) {
        Step "$former's own Install Update takes $viaTag first"
        $updater = Get-Updater $runningRoot $runningName $formerNumber $codeYear
        $deployed = Invoke-Update $updater $Via $codeYear
        $viaRoot = [string]$deployed.Root
        Check ([string]$deployed.Version -eq $viaTag) "$former installed $viaTag (it says '$([string]$deployed.Version)')"
        Check ($viaRoot -eq (Join-Path $formerVersions $viaTag)) "into its own versions folder ($viaRoot)"
        Check ((FormerPointer) -eq $viaTag) "$former's current.txt names $viaTag (it names '$(FormerPointer)')"
        Check (Test-Path (Join-Path $viaRoot "bin\R$codeYear\$viaName.$viaNumber.dll")) "$viaTag is $viaName, lying in $former's folder"
        if ($script:failures -gt 0) { throw "$former $formerTag did not take $viaTag; nothing further can be checked." }
        $runningName = $viaName
        $runningTag = $viaTag
        $runningRoot = $viaRoot
        $behind = @((Join-Path $viaRoot "bin\R{0}\$former.$viaNumber.dll")) + $behind
    }
    $runningNumber = $runningTag.TrimStart("v", "V")

    Step "$runningName $runningTag takes this release with its own Install Update"
    $updater = Get-Updater $runningRoot $runningName $runningNumber $codeYear
    # the release file that version looks for: the package under its own name
    $package = Join-Path $repo "dist\$runningName.zip"
    $packageInfo = $updater.GetMethod("InspectPackage").Invoke($null, @([string]$package))
    Check ($null -ne $packageInfo -and [string]$packageInfo.Version -eq $tag) "$runningName recognises the package as $tag"
    $deployed = Invoke-Update $updater $package $codeYear
    $deployedRoot = [string]$deployed.Root
    Check ([string]$deployed.Version -eq $tag) "$runningName installed $tag (it says '$([string]$deployed.Version)')"
    Check ($deployedRoot -eq (Join-Path $formerVersions $tag)) "into the folder $former's loader looks in ($deployedRoot)"
    Check ((FormerPointer) -eq $tag) "$former's current.txt names $tag (it names '$(FormerPointer)')"
    Check (-not (Test-Path $root)) "nothing was put under $root on the side"

    # what that Install Update then asks to take over the running session
    $switchTo = [string]$updater.GetMethod("FindAssembly").Invoke($null, @($deployedRoot, [string]$codeYear))
    Check ($switchTo -eq (Join-Path $deployedRoot "bin\R$codeYear\$runningName.$number.dll")) "$runningName's Install Update finds the hand-over under its name ($switchTo)"

    # what the installed loader starts at the next Revit start
    $locator = (Get-Code (FormerLoader $codeYear)).GetType("$former.Loader.Locator", $true)
    $candidates = $locator.GetMethod("Candidates")
    foreach ($year in $Years) {
        $found = @($candidates.Invoke($null, @([string]$formerRoot, [string]$year)))
        $handover = Join-Path $deployedRoot "bin\R$year\$former.$number.dll"
        Check ($found.Count -ge 1 -and [string]$found[0] -eq $handover) "Revit $($year): $former's loader starts the hand-over of $tag ($([string]$found[0]))"
        $fallBack = @($behind | ForEach-Object { $_ -f $year })
        $rest = @($found | Select-Object -Skip 1 | ForEach-Object { [string]$_ })
        Check (($rest -join "|") -eq ($fallBack -join "|")) "Revit $($year): and has the version before to fall back on ($($rest -join ', '))"
        Check (Test-Path (Join-Path $deployedRoot "bin\R$year\DCAutomate.$number.dll")) "Revit $($year): the DCAutomate build it hands over to lies beside it"
    }

    Step "DCAutomate, started from $former's folder, updates itself there"
    # this release's own updater, as it runs once Revit has been restarted
    $updater = Get-Updater $deployedRoot "DCAutomate" $number $codeYear
    $installedAs = $updater.GetProperty("InstalledAs").GetValue($null)
    Check ($null -ne $installedAs -and [string]$installedAs.Name -eq $former) "it knows it was installed as $former ('$([string]$installedAs.Name)')"
    $deployed = Invoke-Update $updater (Join-Path $repo "dist\DCAutomate.zip") $codeYear
    $againRoot = [string]$deployed.Root
    $again = Split-Path -Leaf $againRoot
    Check ($again -like "${tag}_*" -and (Split-Path -Parent $againRoot) -eq $formerVersions) "the same version again lands beside it in $former's folder ($againRoot)"
    Check ((FormerPointer) -eq $again) "$former's current.txt names $again (it names '$(FormerPointer)')"
    Check (-not (Test-Path $root)) "and still nothing was put under $root"
    foreach ($year in $Years) {
        $found = @($candidates.Invoke($null, @([string]$formerRoot, [string]$year)))
        Check ($found.Count -ge 1 -and [string]$found[0] -eq (Join-Path $againRoot "bin\R$year\$former.$number.dll")) "Revit $($year): $former's loader starts it from there ($([string]$found[0]))"
    }

    # --- B. the DCAutomate setup over it, while a Revit session still runs the former name ---
    # what that session keeps open: the former name's loader and the version it runs
    foreach ($path in @((FormerLoader $Years[0]), (Join-Path $formerVersions "$formerTag\bin\R$($Years[0])\$former.$formerNumber.dll"))) {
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
    Step "$former has made way"
    foreach ($year in $Years) {
        Check (-not (Test-Path (Join-Path $addinsRoot "$year\$former.addin"))) "Revit $year no longer has $former.addin"
    }
    # everything nobody holds is gone ...
    foreach ($year in ($Years | Select-Object -Skip 1)) {
        Check (-not (Test-Path (Join-Path $addinsRoot "$year\$former"))) "Revit $year no longer has $former's loader"
    }
    $left = @(Get-ChildItem -LiteralPath $formerVersions -Force -Directory | ForEach-Object { $_.Name })
    Check (($left -join ", ") -eq $formerTag) "of $former's versions only the one a Revit session holds is left ($($left -join ', '))"
    Check (-not (Test-Path $formerPointer)) "$former's current.txt is gone"
    Check (-not (Test-Path (Join-Path $formerRoot "unins000.exe"))) "$former's uninstaller is gone"
    # ... and what the running session holds is as it was
    foreach ($held in $heldFormer) {
        $held.Stream.Dispose()
        Check ((Test-Path $held.Path) -and (Get-FileHash -LiteralPath $held.Path -Algorithm SHA256).Hash -eq $held.Hash) "left alone while in use: $($held.Path)"
    }
    $entry = Uninstall-Entry
    Check ($null -ne $entry -and [string]$entry.DisplayName -eq "DCAutomate v$number (Revit add-in)") "Windows lists DCAutomate v$number in $former's place ('$([string]$entry.DisplayName)')"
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
$loaded = Join-Path $versions "$tag\bin\R$($Years[0])\DCAutomate.$number.dll"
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
    # the Revit session that had the former name loaded is gone: so is the rest of it
    Check (-not (Test-Path $formerRoot)) "nothing is left under $formerRoot"
    foreach ($year in $Years) {
        Check (-not (Test-Path (Join-Path $addinsRoot "$year\$former"))) "Revit $year no longer has $former's loader"
        Check (-not (Test-Path (Join-Path $addinsRoot "$year\$former.addin"))) "Revit $year still has no $former.addin"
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
        Check (-not (Test-Path (Join-Path $addinsRoot "$year\DCAutomate.addin"))) "Revit $year no longer has DCAutomate.addin"
        Check (-not (Test-Path (Join-Path $addinsRoot "$year\DCAutomate"))) "Revit $year no longer has the loader"
    }
    foreach ($known in $formerSetups) {
        $knownRoot = Join-Path $env:APPDATA $known.Name
        Check (-not (Test-Path $knownRoot)) "nothing is left under $knownRoot"
    }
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

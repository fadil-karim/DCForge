<#
.SYNOPSIS
  Compares DCAccelerate's number and text helpers with IronPython 2.7.12 on one
  runtime: .NET Framework 4.8 (Revit 2022-2024) or .NET 8 (Revit 2025+).

.DESCRIPTION
  Py.Str, Py.Repr, Py.Fmt, Py.Pct, Py.Round, Py.Float, the math and string
  helpers, Json.Dumps and PyCsv are ports of IronPython 2.7.12's own code
  calling the same .NET methods, so they must print what pyRevit printed on
  the same runtime (docs/PORTING.md section 7.1). This script checks that
  on the runtime given:

    1. builds tools\PyParity\Host - IronPython 2.7.12 hosted on that runtime;
    2. runs tools\PyParity\gen.py under it: about 40,000 cases, the expected
       text of each computed by IronPython there, written as C# into
       tools\PyParity\Check\obj\cases\<framework>\ (build output);
    3. builds tools\PyParity\Check - those cases compiled with the Core
       sources for the same runtime - and runs it.

  It ends with "IronPython parity on <framework>: <n> cases, <m> differences"
  and fails when m is not 0, after listing the first 60 differences. It also
  says how many expected texts differ from the checked-in
  tests\DCAccelerate.Tests\PyIronGeneratedTests.cs (IronPython on .NET 8): on
  net48 that is IronPython's own difference between the two runtimes -
  information, not a failure.

  net8.0 runs on any OS with the .NET 8 SDK (Linux included, through pwsh).
  net48 runs on Windows only; elsewhere it can only be built:
      dotnet build tools/PyParity/Host -f net48
  The IronPython packages are restored for these two programs alone; nothing
  of them is shipped with the add-in. Works in Windows PowerShell 5 and pwsh 7.

.PARAMETER Framework
  net48 (default) or net8.0.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\pyparity.ps1 -Framework net48

.EXAMPLE
  pwsh tools/pyparity.ps1 -Framework net8.0
#>
[CmdletBinding()]
param(
    [ValidateSet("net48", "net8.0")]
    [string]$Framework = "net48"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$parity = Join-Path (Join-Path $root "tools") "PyParity"
$hostProject = Join-Path $parity "Host"
$checkProject = Join-Path $parity "Check"
$generator = Join-Path $parity "gen.py"
$casesDir = Join-Path (Join-Path (Join-Path $checkProject "obj") "cases") $Framework
$cases = Join-Path $casesDir "PyIronCases.g.cs"
$baseline = Join-Path (Join-Path (Join-Path $root "tests") "DCAccelerate.Tests") "PyIronGeneratedTests.cs"

function Fail([string]$message) {
    if ($env:GITHUB_ACTIONS -eq "true") { Write-Host "::error::$message" }
    Write-Host $message
    exit 1
}

$onWindows = [System.Environment]::OSVersion.Platform -eq [System.PlatformID]::Win32NT
if ($Framework -eq "net48" -and -not $onWindows) {
    Fail ".NET Framework 4.8 runs on Windows only: use -Framework net8.0 here (net48 can still be built: dotnet build tools/PyParity/Host -f net48)"
}

# the program for each runtime: net48 builds an .exe, net8.0 a .dll for the dotnet host
function Invoke-Built([string]$project, [string]$name, [string[]]$arguments) {
    $bin = Join-Path (Join-Path (Join-Path $project "bin") "Release") $Framework
    if ($Framework -eq "net48") { & (Join-Path $bin "$name.exe") @arguments }
    else { & dotnet (Join-Path $bin "$name.dll") @arguments }
}

$clock = [System.Diagnostics.Stopwatch]::StartNew()
& dotnet build $hostProject -c Release -f $Framework -v q -nologo
if ($LASTEXITCODE -ne 0) { Fail "tools\PyParity\Host does not build for $Framework" }

if (-not (Test-Path $casesDir)) { New-Item -ItemType Directory -Path $casesDir | Out-Null }
if (Test-Path $cases) { Remove-Item $cases -Force }
Write-Host "Computing the expected texts with IronPython 2.7.12 on $Framework ..."
Invoke-Built $hostProject "PyParityHost" @($generator, $cases)
if ($LASTEXITCODE -ne 0 -or -not (Test-Path $cases)) { Fail "tools\PyParity\gen.py failed under IronPython on $Framework" }

& dotnet build $checkProject -c Release -f $Framework -v q -nologo
if ($LASTEXITCODE -ne 0) { Fail "tools\PyParity\Check does not build for $Framework" }

Invoke-Built $checkProject "PyParityCheck" @("--cases", $cases, "--baseline", $baseline)
$code = $LASTEXITCODE
Write-Host ("({0:0} s)" -f $clock.Elapsed.TotalSeconds)
if ($code -ne 0) { Fail "DCAccelerate's number text differs from IronPython 2.7.12 on $Framework (see the differences listed above)" }
exit 0

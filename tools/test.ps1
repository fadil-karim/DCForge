<#
.SYNOPSIS
  Runs the unit tests. On the build server every failing test also becomes
  an annotation on the run, so it shows on the run's summary page.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\test.ps1
#>
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$results = Join-Path $root "TestResults"
if (Test-Path $results) { Remove-Item $results -Recurse -Force }

& dotnet test (Join-Path $root (Join-Path "tests" "DCAccelerate.Tests")) --nologo --logger "trx;LogFileName=tests.trx" --results-directory $results
$code = $LASTEXITCODE

$trxPath = Join-Path $results "tests.trx"
if ($code -ne 0 -and $env:GITHUB_ACTIONS -eq "true") {
    if (Test-Path $trxPath) {
        [xml]$trx = Get-Content $trxPath -Raw
        $failed = @($trx.TestRun.Results.UnitTestResult | Where-Object { $_.outcome -eq "Failed" })
        foreach ($test in ($failed | Select-Object -First 9)) {
            $message = ([string]$test.Output.ErrorInfo.Message) -replace "\r?\n", " | "
            if ($message.Length -gt 900) { $message = $message.Substring(0, 900) + " ..." }
            Write-Host "::error title=$($test.testName)::$message"
        }
        if ($failed.Count -gt 9) { Write-Host "::error::... and $($failed.Count - 9) more failing tests" }
    }
    else {
        Write-Host "::error::dotnet test failed before it produced any results (exit code $code)"
    }
}
exit $code

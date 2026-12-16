<#
.SYNOPSIS
  Makes sure Inno Setup (ISCC.exe) is on the build server; installs it with
  Chocolatey when it is not. installer\build.ps1 finds it from there.
#>
$ErrorActionPreference = "Stop"
$known = @(
    (Get-Command ISCC.exe -ErrorAction SilentlyContinue | ForEach-Object { $_.Source }),
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 7\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 7\ISCC.exe"
) | Where-Object { $_ -and (Test-Path $_) }

if (-not $known) {
    Write-Host "Inno Setup is not here yet - installing it"
    & choco install innosetup -y --no-progress
    if ($LASTEXITCODE -ne 0) { throw "choco install innosetup failed ($LASTEXITCODE)" }
    $known = @(
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles(x86)}\Inno Setup 7\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 7\ISCC.exe"
    ) | Where-Object { Test-Path $_ }
}
if (-not $known) { throw "Inno Setup was installed but ISCC.exe is in none of the usual folders" }
Write-Host "Inno Setup: $($known | Select-Object -First 1)"

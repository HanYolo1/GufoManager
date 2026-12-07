<#
.SYNOPSIS
  For developers building from source: rebuilds Gufo Manager from this repository and reinstalls it.
  Gufo servers keep running. To install or update Gufo Manager as a user, use the setup
  (GufoManager-<version>-setup.exe) from the GitHub releases, or the Updates page, instead.

.DESCRIPTION
  1. Builds into a temporary folder first, so a failed build leaves the installed app as it was.
  2. Closes the running Gufo Manager (GufoManager.exe --quit; older versions are ended after 15 s).
  3. Copies the new build into the install folder and starts it again.
  Run it from your own terminal, not from an app that redirects AppData (such as a Claude session):
    powershell -ExecutionPolicy Bypass -File .\scripts\reinstall.ps1   (from the repository folder)
#>
param(
    [string]$Destination = (Join-Path $env:LOCALAPPDATA 'Programs\GufoManager'),
    [switch]$NoStart
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$exe = Join-Path $Destination 'GufoManager.exe'

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'The .NET 10 SDK is needed to build Gufo Manager: https://dot.net' }

$stage = Join-Path ([IO.Path]::GetTempPath()) ('GufoManager-build-' + [guid]::NewGuid().ToString('N'))
Write-Host 'Building Gufo Manager...'
dotnet publish (Join-Path $repo 'src\GufoManager.App') -c Release -o $stage --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'The build failed; the installed Gufo Manager wasn''t changed.' }

try {
    $running = @(Get-Process GufoManager -ErrorAction SilentlyContinue | Where-Object { $_.Path -and ($_.Path -ieq $exe) })
    if ($running.Count -gt 0) {
        Write-Host 'Closing Gufo Manager (Gufo servers keep running)...'
        if (Test-Path $exe) { Start-Process $exe -ArgumentList '--quit' }
        $deadline = (Get-Date).AddSeconds(15)
        while ((Get-Date) -lt $deadline -and ($running | Where-Object { -not $_.HasExited })) { Start-Sleep -Milliseconds 300 }
        $left = @($running | Where-Object { -not $_.HasExited })
        if ($left.Count -gt 0) {
            # A version from before --quit: end it. Its "didn't close normally" note is cleared below.
            $left | Stop-Process -Force
            Start-Sleep 1
            Remove-Item (Join-Path $env:LOCALAPPDATA 'GufoManager\running.marker') -ErrorAction SilentlyContinue
        }
    }

    New-Item -ItemType Directory -Force $Destination | Out-Null
    Copy-Item (Join-Path $stage '*') $Destination -Recurse -Force
    Write-Host "Installed into $Destination"
}
finally { Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue }

if (-not $NoStart) { Start-Process $exe; Write-Host 'Started Gufo Manager.' }

<#
.SYNOPSIS
  Records a Gufo release's output as test fixtures, for checking Gufo Manager against it.

.DESCRIPTION
  Read-only: runs only `gufo --version`, `gufo --help`, `gufo serve --help`, `gufo serve <kind> --help` for every
  kind, `gufo model --help` and `gufo model list --json`. It never starts a server, downloads a model or changes
  Gufo's files. The output goes to tests\GufoManager.Tests\Fixtures\gufo-<version>\ with your user folder and user
  name replaced (C:\Users\user, "user"), in the same file names the tests read.

  Optionally -TextLog copies the first lines of a text server's last start from its log (load, first requests)
  as text-log.txt, redacted the same way. Read the files before committing them.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File scripts\record-gufo-fixtures.ps1 -Gufo C:\Gufo\gufo.exe
.EXAMPLE
  powershell -ExecutionPolicy Bypass -File scripts\record-gufo-fixtures.ps1 -TextLog "$env:LOCALAPPDATA\GufoManager\logs\text.log"
#>
param(
    [string]$Gufo = "gufo.exe",
    [string]$TextLog = "",
    [int]$TextLogLines = 60
)
$ErrorActionPreference = 'Stop'

$exe = (Get-Command $Gufo -ErrorAction SilentlyContinue).Source
if (-not $exe) { throw "gufo.exe not found: $Gufo (pass -Gufo with its full path)" }

$kinds = 'llm', 'asr', 'tts', 'embedding', 'rerank', 'image', 'video', 'decision', 'audio-generation'
$userDir = [Environment]::GetFolderPath('UserProfile')
$userName = [Environment]::UserName

function Hide-Personal([string]$text) {
    # The user folder, as written and as JSON writes it (backslashes doubled), then the user name on its own.
    $text = $text.Replace($userDir, 'C:\Users\user').Replace($userDir.Replace('\', '\\'), 'C:\\Users\\user')
    if ($userName.Length -ge 3) {
        $text = [regex]::Replace($text, '(?<![\w])' + [regex]::Escape($userName) + '(?![\w])', 'user', 'IgnoreCase')
    }
    return $text
}

function Invoke-Gufo([string[]]$arguments) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $exe
    $psi.Arguments = ($arguments | ForEach-Object { if ($_ -match '\s') { '"' + $_ + '"' } else { $_ } }) -join ' '
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.StandardOutputEncoding = [Text.Encoding]::UTF8
    $psi.CreateNoWindow = $true
    $p = [Diagnostics.Process]::Start($psi)
    $out = $p.StandardOutput.ReadToEndAsync()
    $err = $p.StandardError.ReadToEndAsync()
    if (-not $p.WaitForExit(120000)) { $p.Kill(); throw "gufo $($psi.Arguments) took more than 2 minutes" }
    if ($p.ExitCode -ne 0) { throw "gufo $($psi.Arguments) failed ($($p.ExitCode)): $($err.Result)" }
    return $out.Result
}

$utf8 = New-Object System.Text.UTF8Encoding($false)
function Save([string]$name, [string]$text) {
    [IO.File]::WriteAllText((Join-Path $script:dir $name), (Hide-Personal $text).Replace("`r`n", "`n"), $utf8)
    Write-Host "  $name"
}

$version = Invoke-Gufo @('--version')
if ($version -notmatch 'gufo version (\d+\.\d+\.\d+)') { throw "Couldn't read the version from: $version" }
$dir = Join-Path $PSScriptRoot "..\tests\GufoManager.Tests\Fixtures\gufo-$($Matches[1])"
$dir = [IO.Path]::GetFullPath($dir)
New-Item -ItemType Directory -Force $dir | Out-Null
Write-Host "Recording Gufo $($Matches[1]) from $exe into $dir"

Save 'version.txt' $version
Save 'help.txt' (Invoke-Gufo @('--help'))
Save 'serve-help.txt' (Invoke-Gufo @('serve', '--help'))
foreach ($k in $kinds) {
    try { Save "serve-$k-help.txt" (Invoke-Gufo @('serve', $k, '--help')) }
    catch { Write-Warning "serve $k --help: $($_.Exception.Message) (a kind this Gufo doesn't have?)" }
}
Save 'model-help.txt' (Invoke-Gufo @('model', '--help'))
Save 'model-list.json' (Invoke-Gufo @('model', 'list', '--json'))

if ($TextLog) {
    # The last start of the text server: from its last "==== " marker, the first lines.
    $lines = [IO.File]::ReadAllLines($TextLog)
    $start = 0
    for ($i = $lines.Length - 1; $i -ge 0; $i--) { if ($lines[$i].StartsWith('==== ')) { $start = $i; break } }
    $count = [Math]::Min($TextLogLines, $lines.Length - $start)
    Save 'text-log.txt' (($lines[$start..($start + $count - 1)] -join "`n") + "`n")
}

Write-Host ""
Write-Host "Done. Read the files before committing them (they should hold no personal paths or names), then follow"
Write-Host "docs\gufo-compatibility.md."

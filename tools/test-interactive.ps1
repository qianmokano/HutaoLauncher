# Runs build.ps1 -Test in the logged-on desktop session, for use over SSH where game windows are not visible.
# Uses a one-off scheduled task that is removed afterwards. Needs an elevated shell and a logged-on desktop.
# Usage: tools/test-interactive.ps1 [-Publish] [-DotNet <path to dotnet.exe>] [-TimeoutSec 600]
param([switch]$Publish, [string]$DotNet = 'dotnet', [int]$TimeoutSec = 600)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
if (-not (Get-Process explorer -ErrorAction SilentlyContinue)) { throw 'No user is logged on to the desktop' }

$out = Join-Path (Split-Path $PSScriptRoot -Parent) 'artifacts'
$log = Join-Path $out 'test-interactive.log'
$done = "$log.exitcode"
New-Item -ItemType Directory -Force $out | Out-Null
Remove-Item $log, $done -ErrorAction SilentlyContinue

function Quote($s) { "'" + $s.Replace("'", "''") + "'" }
$publishArg = if ($Publish) { '-Publish' } else { '' }
$command = @"
[Console]::OutputEncoding = [Text.Encoding]::UTF8
powershell.exe -NoProfile -ExecutionPolicy Bypass -File $(Quote "$PSScriptRoot\build.ps1") -Test $publishArg -DotNet $(Quote $DotNet) 2>&1 |
    ForEach-Object { "`$_" } | Out-File $(Quote $log) -Encoding utf8
Set-Content $(Quote $done) `$LASTEXITCODE
"@
$encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($command))

$name = 'HutaoLauncher-test'
$action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoProfile -WindowStyle Hidden -EncodedCommand $encoded"
$user = [Security.Principal.WindowsIdentity]::GetCurrent().Name
$principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Highest
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
Register-ScheduledTask -TaskName $name -Action $action -Principal $principal -Settings $settings -Force | Out-Null
try {
    Start-ScheduledTask $name
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while (-not (Test-Path $done) -and $clock.Elapsed.TotalSeconds -lt $TimeoutSec) { Start-Sleep 1 }
}
finally {
    Stop-ScheduledTask $name -ErrorAction SilentlyContinue
    Unregister-ScheduledTask $name -Confirm:$false
}

if (Test-Path $log) { Get-Content $log -Encoding UTF8 }
if (-not (Test-Path $done)) { throw "Timed out after $TimeoutSec s" }
exit [int](Get-Content $done)

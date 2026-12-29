# Installs, self-updates, reinstalls and uninstalls the real setup program. Needs an elevated shell and a
# logged-on desktop. Refuses to run where the launcher is installed.
# Usage: tools/build.ps1 -Publish -Installer; tools/test-installer.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$app = Join-Path $root 'artifacts\publish\HutaoLauncher'
$version = ([xml](Get-Content "$root\Directory.Build.props")).SelectSingleNode('//Version').InnerText
$setup = Join-Path $root "artifacts\HutaoLauncher-$version-Setup.exe"
$target = "$env:ProgramFiles\HutaoLauncher"
$key = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\HutaoLauncher_is1'
$shortcut = "$env:ProgramData\Microsoft\Windows\Start Menu\Programs\HutaoLauncher.lnk"
$log = Join-Path $root 'artifacts\setup.log'

if (-not (Test-Path $setup)) { throw 'Run tools/build.ps1 -Publish -Installer first' }
if ((Test-Path $target) -or (Test-Path $key)) { throw 'HutaoLauncher is already installed on this computer' }
if (Get-Process HutaoLauncher -ErrorAction SilentlyContinue) { throw 'Close HutaoLauncher first' }

function Assert($condition, $message) { if (-not $condition) { throw $message } }
function Invoke-Setup($path) {
    $process = Start-Process $path '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$log`"" -PassThru
    # Reading the handle keeps the exit code available
    $null = $process.Handle
    if (-not $process.WaitForExit(300000)) { throw "$path did not exit" }
    $process.ExitCode
}
function Stop-Launcher {
    $running = @(Get-Process HutaoLauncher -ErrorAction SilentlyContinue)
    $running | Stop-Process -Force
    $running | Wait-Process -ErrorAction SilentlyContinue
}
function Assert-Installed($name) {
    foreach ($file in @(Get-Content "$app\files.txt") + 'files.txt') {
        Assert ((Test-Path "$target\$file") -and (Get-FileHash "$target\$file").Hash -eq (Get-FileHash "$app\$file").Hash) "${name}: $file is wrong"
    }
    Assert ((Get-ItemProperty $key).DisplayVersion -eq $version) "${name}: wrong version is registered"
    Assert (Test-Path $shortcut) "${name}: no shortcut"
    Write-Host "${name}: passed"
}

try {
    # Takes over a folder that was unpacked by hand, with a file the new version no longer has
    New-Item -ItemType Directory -Force "$target\old" | Out-Null
    Set-Content "$target\old\gone.txt" 'old'
    Set-Content "$target\files.txt" 'old/gone.txt'
    Set-Content "$target\user.txt" 'user'
    Assert ((Invoke-Setup $setup) -eq 0) 'install: setup failed'
    Assert (-not (Test-Path "$target\old")) 'install: old files are left'
    Assert (Test-Path "$target\user.txt") 'install: user file was removed'
    Assert-Installed 'install'

    # Self-update to a version with one more file
    $new = "$target\.update\new"
    New-Item -ItemType Directory -Force "$new\added" | Out-Null
    Copy-Item "$app\*" $new -Recurse
    Set-Content "$new\added\new.txt" 'new'
    Add-Content "$new\files.txt" 'added/new.txt'
    Set-ItemProperty $key DisplayVersion '0.0.1'
    $updater = Start-Process "$new\HutaoLauncher.exe" '--apply-update 2147483644' -WorkingDirectory $new -PassThru
    Assert ($updater.WaitForExit(180000)) 'update: updater did not exit'
    Assert (Test-Path "$target\added\new.txt") 'update: not applied'
    Assert ((Get-ItemProperty $key).DisplayVersion -eq $version) 'update: registered version was not changed'
    Write-Host 'update: passed'

    # The updated launcher is still open
    Start-Sleep 3
    Assert (Get-Process HutaoLauncher -ErrorAction SilentlyContinue) 'running: launcher is not open'
    Assert ((Invoke-Setup $setup) -ne 0) 'running: setup did not stop'
    $null = Invoke-Setup "$target\unins000.exe"
    Start-Sleep 5
    Assert (Test-Path "$target\HutaoLauncher.exe") 'running: uninstaller did not stop'
    Write-Host 'running: passed'
    Stop-Launcher

    Assert ((Invoke-Setup $setup) -eq 0) 'reinstall: setup failed'
    Assert (-not (Test-Path "$target\added")) 'reinstall: old files are left'
    Assert-Installed 'reinstall'

    # Files the installer does not know about, as left by a self-update
    New-Item -ItemType Directory -Force "$target\added", "$target\.update\old" | Out-Null
    Set-Content "$target\added\new.txt" 'new'
    Add-Content "$target\files.txt" 'added/new.txt'
    Set-Content "$target\.update\old\x.txt" 'x'
    $data = "$env:LOCALAPPDATA\HutaoLauncher"
    New-Item -ItemType Directory -Force $data | Out-Null
    Set-Content "$data\keep.txt" 'keep'
    # The uninstaller continues in a copy of itself
    $null = Invoke-Setup "$target\unins000.exe"
    for ($i = 0; $i -lt 60 -and ((Test-Path $key) -or (Test-Path "$target\unins000.exe")); $i++) { Start-Sleep 1 }
    Start-Sleep 2
    $left = @(Get-ChildItem $target -Recurse -Force | ForEach-Object { $_.FullName.Substring($target.Length + 1) })
    Assert (($left -join ',') -eq 'user.txt') "uninstall: left $($left -join ', ')"
    Assert (-not (Test-Path $key)) 'uninstall: still registered'
    Assert (-not (Test-Path $shortcut)) 'uninstall: shortcut is left'
    Assert (Test-Path "$data\keep.txt") 'uninstall: user data was removed'
    Remove-Item "$data\keep.txt", "$target\user.txt"

    # Without other files the folder goes away as well
    Assert ((Invoke-Setup $setup) -eq 0) 'clean: setup failed'
    $null = Invoke-Setup "$target\unins000.exe"
    for ($i = 0; $i -lt 60 -and (Test-Path $target); $i++) { Start-Sleep 1 }
    Assert (-not (Test-Path $target)) 'clean: folder is left'
    Write-Host 'uninstall: passed'
}
catch {
    if (Test-Path $log) { Get-Content $log -Tail 40 }
    throw
}
finally {
    Stop-Launcher
}

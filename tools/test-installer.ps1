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
$desktop = "$env:PUBLIC\Desktop\HutaoLauncher.lnk"
$log = Join-Path $root 'artifacts\setup.log'
$fakeGame = Join-Path $env:TEMP 'YuanShen.exe'

if (-not (Test-Path $setup)) { throw 'Run tools/build.ps1 -Publish -Installer first' }
if ((Test-Path $target) -or (Test-Path 'D:\HutaoLauncher') -or (Test-Path $key)) { throw 'HutaoLauncher is already installed on this computer' }
if (Get-Process HutaoLauncher, YuanShen, GenshinImpact -ErrorAction SilentlyContinue) { throw 'Close HutaoLauncher and the game first' }

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
$theme = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize'
$oldTheme = (Get-ItemProperty $theme -ErrorAction SilentlyContinue).AppsUseLightTheme

function Assert($condition, $message) { if (-not $condition) { throw $message } }
function Invoke-Setup($path, $folder = $target) {
    $process = Start-Process $path '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$log`"", "/DIR=`"$folder`"" -PassThru
    # Reading the handle keeps the exit code available
    $null = $process.Handle
    if (-not $process.WaitForExit(300000)) { throw "$path did not exit" }
    $process.ExitCode
}
function Open-Setup($arguments) {
    $process = Start-Process $setup $arguments -PassThru
    for ($i = 0; $i -lt 60 -and -not (Get-Element $process 'PrimaryButton'); $i++) { Start-Sleep -Milliseconds 500 }
    Assert (Get-Element $process 'PrimaryButton') 'window did not open'
    $process
}
function Get-Element($process, $id) {
    $process.Refresh()
    if ($process.HasExited -or $process.MainWindowHandle -eq 0) { return }
    $condition = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::AutomationIdProperty), $id
    [Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle).FindFirst('Descendants', $condition)
}
function Invoke-Button($process) {
    (Get-Element $process 'PrimaryButton').GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
}
function Wait-Done($process, $name) {
    Start-Sleep 1
    # The button is hidden while files are copied
    for ($i = 0; $i -lt 180; $i++) {
        $button = Get-Element $process 'PrimaryButton'
        if ($button -and -not $button.Current.IsOffscreen) { break }
        Start-Sleep 1
    }
    $problem = Get-Element $process 'ErrorText'
    if ($problem -and $problem.Current.Name) { throw "${name}: $($problem.Current.Name)" }
    Assert ($i -lt 180) "${name}: did not finish"
}
function Save-Screen($name) {
    $size = [Windows.Forms.Screen]::PrimaryScreen.Bounds.Size
    $image = New-Object Drawing.Bitmap $size.Width, $size.Height
    $graphics = [Drawing.Graphics]::FromImage($image)
    $graphics.CopyFromScreen(0, 0, 0, 0, $size)
    $image.Save("$root\artifacts\$name.png")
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

function Assert-Protected($folder, $name) {
    Assert (Get-Acl $folder).AreAccessRulesProtected "${name}: folder inherits permissions"
    $write = [Security.AccessControl.FileSystemRights]'Write, Delete, ChangePermissions, TakeOwnership'
    foreach ($item in $folder, "$folder\HutaoLauncher.exe") {
        $open = (Get-Acl $item).GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier]) |
            Where-Object { $_.IdentityReference.Value -notin 'S-1-5-18', 'S-1-5-32-544' -and ($_.FileSystemRights -band $write) }
        Assert (-not $open) "${name}: others can change $item"
    }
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

    # The updater holds this mutex even when neither launcher executable is running.
    $maintenance = [Threading.Mutex]::new($true, 'Global\HutaoLauncher.Maintenance')
    try {
        Assert ((Invoke-Setup $setup) -ne 0) 'maintenance: setup ignored the updater'
        $null = Invoke-Setup "$target\unins000.exe"
        Start-Sleep 5
        Assert-Installed 'maintenance'
    }
    finally {
        $maintenance.ReleaseMutex()
        $maintenance.Dispose()
    }

    # A move must check the registered executable, even when the destination is empty.
    $move = Join-Path $env:ProgramFiles "HutaoLauncher-test-$([guid]::NewGuid())"
    Copy-Item "$env:SystemRoot\System32\cmd.exe" "$target\HutaoLauncher.exe" -Force
    try {
        Assert ((Invoke-Setup $setup $move) -ne 0) 'move: accepted a downgrade'
        Assert ((Get-ItemProperty $key).InstallLocation.TrimEnd('\') -eq $target) 'move: lost old registration'
        Assert (Test-Path "$target\unins000.exe") 'move: removed original uninstaller'
    }
    finally {
        Copy-Item "$app\HutaoLauncher.exe" "$target\HutaoLauncher.exe" -Force
    }
    # A file in place of the parent folder makes creating the target impossible.
    Set-Content $move 'not a directory'
    try {
        Assert ((Invoke-Setup $setup "$move\HutaoLauncher") -ne 0) 'move: accepted an invalid destination'
        Assert-Installed 'failed move'
    }
    finally { Remove-Item $move }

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

    # The window: installs to drive D when there is one, and locks the folder down
    $drive = Get-CimInstance Win32_LogicalDisk -Filter "DeviceID='D:'"
    $first = if ($drive.DriveType -eq 3 -and $drive.FileSystem -eq 'NTFS') { 'D:\HutaoLauncher' } else { $target }
    # Start-Process does not accept empty arguments
    $ui = Open-Setup '/UI'
    Assert ((Get-Element $ui 'PathText').Current.Name -eq $first) 'window: wrong default location'
    Save-Screen 'setup-1-options'
    Invoke-Button $ui
    Start-Sleep -Milliseconds 2500
    Save-Screen 'setup-2-progress'
    Wait-Done $ui 'window'
    Save-Screen 'setup-3-done'
    Assert ((Get-ItemProperty $key).InstallLocation.TrimEnd('\') -eq $first) 'window: installed somewhere else'
    if ($first -ne $target) {
        Assert-Protected $first 'window'
    }
    # The button now opens the launcher
    Invoke-Button $ui
    Start-Sleep 8
    Assert (@(Get-Process HutaoLauncher -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq "$first\HutaoLauncher.exe" }).Count -eq 1) 'window: launcher was not opened'
    Write-Host 'window: passed'

    # An update stopped halfway: the executable is gone and the old files are in .update. Setup offers to repair it in place
    Stop-Launcher
    New-Item -ItemType Directory -Force "$first\.update\old" | Out-Null
    Set-Content "$first\half.txt" 'old'
    Move-Item "$first\HutaoLauncher.exe", "$first\files.txt" "$first\.update\old"
    Add-Content "$first\.update\old\files.txt" 'half.txt'
    $ui = Open-Setup '/UI'
    Assert ((Get-Element $ui 'PathText').Current.Name -eq $first) 'repair: wrong default location'
    Assert (Get-Element $ui 'PrimaryButton').Current.IsEnabled 'repair: refused'
    $ui | Stop-Process
    Assert ((Invoke-Setup $setup $first) -eq 0) 'repair: setup failed'
    Assert (Test-Path "$first\HutaoLauncher.exe") 'repair: executable is missing'
    Assert (-not (Test-Path "$first\half.txt")) 'repair: old files are left'
    Write-Host 'repair: passed'

    if ($first -ne $target) {
        # Deleted by hand: still registered, but the new folder must be locked down again
        Remove-Item $first -Recurse -Force
        Assert ((Invoke-Setup $setup $first) -eq 0) 'deleted: setup failed'
        Assert-Protected $first 'deleted'
        # A folder that an ordinary program put in its place is not trusted
        & icacls.exe $first /setowner *S-1-5-32-545 | Out-Null
        Assert ($LASTEXITCODE -eq 0) 'planted: could not change the owner'
        Assert ((Invoke-Setup $setup $first) -ne 0) 'planted: accepted a folder that others own'
        & icacls.exe $first /setowner *S-1-5-32-544 | Out-Null
        Assert ((Invoke-Setup $setup $first) -eq 0) 'planted: setup failed'
        # Moving away from such a folder leaves its files alone
        & icacls.exe $first /setowner *S-1-5-32-545 | Out-Null
        Assert ((Invoke-Setup $setup $target) -eq 0) 'planted: could not install elsewhere'
        Assert (Test-Path "$first\HutaoLauncher.exe") 'planted: removed files from a folder that others own'
        $null = Invoke-Setup "$target\unins000.exe"
        for ($i = 0; $i -lt 60 -and (Test-Path $target); $i++) { Start-Sleep 1 }
        Start-Sleep 2
        Remove-Item $first -Recurse -Force
        Assert ((Invoke-Setup $setup $first) -eq 0) 'planted: reinstall failed'
        Write-Host 'deleted: passed'
    }
    Start-Process "$first\HutaoLauncher.exe" -WorkingDirectory $first
    Start-Sleep 8

    # Another location: nothing is closed or removed while the game is running. Without the game the open
    # launcher is closed and the old location goes away
    Copy-Item "$env:SystemRoot\System32\cmd.exe" $fakeGame
    $game = Start-Process $fakeGame '/k' -WindowStyle Hidden -PassThru
    Start-Sleep 1
    Assert (Get-Process YuanShen -ErrorAction SilentlyContinue) 'move: stand-in for the game did not start'
    Set-ItemProperty $theme AppsUseLightTheme 0
    $second = if ($first -ne $target) { $target } else { "$env:ProgramFiles\Test Folder\HutaoLauncher" }
    Assert (Test-Path $desktop) 'move: no desktop shortcut to remove'
    $ui = Open-Setup "/DIR=`"$second`""
    (Get-Element $ui 'DesktopBox').GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle()
    Invoke-Button $ui
    Start-Sleep 8
    Assert (Get-Element $ui 'ErrorText').Current.Name 'move: no error while the game is running'
    Assert (Get-Process HutaoLauncher -ErrorAction SilentlyContinue) 'move: launcher was closed while the game is running'
    Assert (Test-Path "$first\HutaoLauncher.exe") 'move: removed while the game is running'
    Save-Screen 'setup-4-error-dark'
    $game | Stop-Process -Force
    $game | Wait-Process -ErrorAction SilentlyContinue
    Invoke-Button $ui
    Wait-Done $ui 'move'
    Assert (-not (Get-Process HutaoLauncher -ErrorAction SilentlyContinue)) 'move: launcher is still open'
    Save-Screen 'setup-5-moved-dark'
    Assert (-not (Test-Path $first)) 'move: old folder is left'
    Assert (Test-Path "$second\HutaoLauncher.exe") 'move: not installed'
    Assert (-not (Test-Path $desktop)) 'move: old desktop shortcut is left'
    Assert ((Get-ItemProperty $key).InstallLocation.TrimEnd('\') -eq $second) 'move: wrong location is registered'
    $ui | Stop-Process
    $null = Invoke-Setup "$second\unins000.exe"
    for ($i = 0; $i -lt 60 -and (Test-Path $second); $i++) { Start-Sleep 1 }
    Assert (-not (Test-Path $second)) 'move: uninstall left files'
    Write-Host 'move: passed'

    # Folders with other files are not touched
    $taken = "$env:SystemDrive\setup-test\HutaoLauncher"
    New-Item -ItemType Directory -Force $taken | Out-Null
    Set-Content "$taken\user.txt" 'user'
    $ui = Open-Setup "/DIR=$taken"
    Assert (-not (Get-Element $ui 'PrimaryButton').Current.IsEnabled) 'taken: can be selected'
    Save-Screen 'setup-6-taken-dark'
    $ui | Stop-Process
    Assert ((Invoke-Setup $setup $taken) -ne 0) 'taken: setup did not stop'
    Assert (-not (Get-Acl $taken).AreAccessRulesProtected) 'taken: permissions were changed'
    Assert ((Get-ChildItem $taken).Name -eq 'user.txt') 'taken: files were changed'
    Remove-Item "$env:SystemDrive\setup-test" -Recurse
    Write-Host 'taken: passed'
}
catch {
    if (Test-Path $log) { Get-Content $log -Tail 40 }
    throw
}
finally {
    Get-Process 'HutaoLauncher-*-Setup' -ErrorAction SilentlyContinue | Stop-Process -Force
    if ($null -ne $oldTheme) { Set-ItemProperty $theme AppsUseLightTheme $oldTheme }
    else { Remove-ItemProperty $theme AppsUseLightTheme -ErrorAction SilentlyContinue }
    Stop-Launcher
    if ($game) { $game | Stop-Process -Force -ErrorAction SilentlyContinue }
    Start-Sleep 1
    Remove-Item $fakeGame -ErrorAction SilentlyContinue
}

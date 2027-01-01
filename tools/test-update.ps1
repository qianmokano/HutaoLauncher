# Runs the real update step on copies of the published app: one good update, and one new version whose UI
# crashes on startup and must be rolled back. Needs an elevated shell and a logged-on desktop.
# Close the launcher first. Usage: tools/build.ps1 -Publish; tools/test-update.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$app = Join-Path $root 'artifacts\publish\HutaoLauncher'
$work = Join-Path $root 'artifacts\update-test'
if (-not (Test-Path "$app\files.txt")) { throw 'Run tools/build.ps1 -Publish first' }
if (Get-Process HutaoLauncher, YuanShen, GenshinImpact -ErrorAction SilentlyContinue) { throw 'Close HutaoLauncher and the game first' }

function Test-Update($name, [bool]$broken) {
    $target = Join-Path $work $name
    $new = Join-Path $target '.update\new'
    New-Item -ItemType Directory -Force $new | Out-Null
    Copy-Item "$app\*" $target -Recurse
    Copy-Item "$app\*" $new -Recurse
    foreach ($folder in @($target, $new)) {
        $config = Join-Path $folder 'HutaoLauncher.runtimeconfig.json'
        $json = Get-Content $config -Raw -Encoding UTF8 | ConvertFrom-Json
        $options = $json.runtimeOptions.configProperties
        if ($options.'HutaoLauncher.UpdateTest' -isnot [bool]) { throw 'Rebuild the app with update test isolation support' }
        $options.'HutaoLauncher.UpdateTest' = $true
        [IO.File]::WriteAllText($config, ($json | ConvertTo-Json -Depth 32))
    }
    # Only in the old version: removed by an update, back after a rollback
    Set-Content "$target\old-only.txt" 'old'
    Add-Content "$target\files.txt" 'old-only.txt'
    # Not in any list: never touched
    Set-Content "$target\user.txt" 'user'
    # The same failure as a publish that misses the compiled XAML
    if ($broken) { Set-Content "$new\HutaoLauncher.pri" 'broken' }

    # Stands in for the old launcher, which is still closing when the updater starts
    $old = Start-Process powershell.exe '-NoProfile -Command Start-Sleep 5' -WindowStyle Hidden -PassThru
    $updater = Start-Process "$new\HutaoLauncher.exe" "--apply-update $($old.Id)" -WorkingDirectory $new -PassThru
    if (-not $updater.WaitForExit(180000)) { throw "${name}: updater did not exit" }
    Start-Sleep 3
    $running = @(Get-Process HutaoLauncher -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq "$target\HutaoLauncher.exe" })
    $running | Stop-Process -Force
    $running | Wait-Process -ErrorAction SilentlyContinue

    if ($running.Count -ne 1) { throw "${name}: expected the launcher to be running, found $($running.Count)" }
    if (-not (Test-Path "$target\.test-data\data.db")) { throw "${name}: isolated database missing" }
    if (Test-Path "$target\.test-data\data.db.bak.pending") { throw "${name}: update still pending" }
    if ((Test-Path "$target\old-only.txt") -ne $broken) { throw "${name}: wrong version is installed" }
    if (-not (Test-Path "$target\user.txt")) { throw "${name}: user file was removed" }
    if ((Get-FileHash "$target\HutaoLauncher.pri").Hash -ne (Get-FileHash "$app\HutaoLauncher.pri").Hash) { throw "${name}: files are damaged" }
    Write-Host "${name}: passed"
}

if (Test-Path $work) { Remove-Item $work -Recurse -Force }
try {
    Test-Update 'good' $false
    Test-Update 'broken' $true
}
finally {
    Get-Process HutaoLauncher -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$work\*" } | Stop-Process -Force
    Get-ChildItem "$work\*\.test-data\error.log" -ErrorAction SilentlyContinue | ForEach-Object { Get-Content $_.FullName -Tail 40 }
}
Remove-Item $work -Recurse -Force

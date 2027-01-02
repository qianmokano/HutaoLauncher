# Build a private copy and capture the actual WinUI pages on the logged-on desktop.
# Run elevated, including over SSH. No running launcher or game is closed.
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
if (-not (Get-Process explorer -ErrorAction SilentlyContinue)) { throw 'No user is logged on to the desktop' }

$root = Split-Path $PSScriptRoot -Parent
$id = [guid]::NewGuid().ToString('N')
$work = Join-Path $root "artifacts\shots-$id"
$app = Join-Path $work 'artifacts\publish\HutaoLauncher'
$name = "HutaoLauncher-shots-$id"
$files = 'home.png', 'play-time.png', 'achievements.png'
try {
    # Build with an alternate entry point only in the copy. Never publish this build.
    New-Item -ItemType Directory "$work\tools" -Force | Out-Null
    Copy-Item "$PSScriptRoot\build.ps1" "$work\tools"
    Copy-Item "$root\external" $work -Recurse
    Copy-Item "$root\Directory.Build.props", "$root\global.json", "$root\LICENSE", "$root\THIRD-PARTY-NOTICES.md", "$root\licenses" $work -Recurse
    robocopy "$root\src" "$work\src" /E /XD bin obj /XJ /R:1 /W:1 /NFL /NDL /NJH /NJS | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "Source copy failed ($LASTEXITCODE)" }
    Copy-Item "$PSScriptRoot\screenshots\*.cs" "$work\src\HutaoLauncher" -Force
    & "$work\tools\build.ps1" -Publish

    $action = New-ScheduledTaskAction -Execute "$app\HutaoLauncher.exe" -WorkingDirectory $app
    $user = [Security.Principal.WindowsIdentity]::GetCurrent().Name
    $principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Highest
    $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit (New-TimeSpan -Minutes 2)
    Register-ScheduledTask -TaskName $name -Action $action -Principal $principal -Settings $settings | Out-Null
    try {
        Start-ScheduledTask $name
        $clock = [Diagnostics.Stopwatch]::StartNew()
        do {
            Start-Sleep 1
            if ($clock.Elapsed.TotalSeconds -gt 110) { throw 'Screenshot capture timed out' }
        } while ((Get-ScheduledTask $name).State -in 'Running', 'Queued')
        if (Test-Path "$app\capture-error.log") { throw (Get-Content "$app\capture-error.log" -Raw -Encoding UTF8) }
        if (-not (Test-Path "$app\complete")) { throw "Screenshot task failed: $((Get-ScheduledTaskInfo $name).LastTaskResult)" }
    }
    finally {
        Stop-ScheduledTask $name -ErrorAction SilentlyContinue
        Unregister-ScheduledTask $name -Confirm:$false
    }

    # Validate all three images before replacing the previous set.
    Add-Type -AssemblyName System.Drawing
    foreach ($file in $files) {
        $image = [Drawing.Image]::FromFile("$app\$file")
        try {
            if ($image.Width -lt 880 -or $image.Height -lt 495) { throw "Unexpected screenshot size: $file" }
            Write-Host "$file $($image.Width)x$($image.Height)"
        }
        finally { $image.Dispose() }
    }
    $out = Join-Path $root 'docs\screenshots'
    New-Item -ItemType Directory $out -Force | Out-Null
    foreach ($file in $files) { Copy-Item "$app\$file" $out -Force }
}
finally {
    if (Test-Path $work) { Remove-Item $work -Recurse -Force }
}

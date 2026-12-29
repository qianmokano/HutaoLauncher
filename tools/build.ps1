# Usage: tools/build.ps1 [-Test] [-Publish [-Installer]] [-DotNet <path to dotnet.exe>]
param([switch]$Test, [switch]$Publish, [switch]$Installer, [string]$DotNet = 'dotnet', [string]$Toolset = 'v143')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root 'artifacts'
function Check($what) { if ($LASTEXITCODE -ne 0) { throw "$what failed ($LASTEXITCODE)" } }

$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$vs = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $vs) { throw 'Visual Studio with the C++ x64 toolset is required' }

# Upstream stub: built from unmodified sources, only the toolset and output folder are overridden
& "$vs\MSBuild\Current\Bin\MSBuild.exe" "$root\external\genshin-fps-unlock\UnlockerStub\UnlockerStub.vcxproj" `
    /nologo /v:minimal /p:Configuration=Release /p:Platform=x64 "/p:PlatformToolset=$Toolset" "/p:OutDir=$out\stub\" "/p:IntDir=$out\obj\stub\"
Check 'UnlockerStub build'

if ($Test) {
    New-Item -ItemType Directory -Force "$out\fakegame", "$out\obj\fakegame" | Out-Null
    $cl = "cl /nologo /utf-8 /std:c++20 /EHsc /MT /O2 /Fo`"$out\obj\fakegame\\`" /Fe`"$out\fakegame\FakeGame.exe`" `"$root\tests\FakeGame\FakeGame.cpp`" /link /SUBSYSTEM:WINDOWS /INCREMENTAL:NO user32.lib"
    $bat = "$out\obj\fakegame\build.cmd"
    Set-Content $bat "@call `"$vs\VC\Auxiliary\Build\vcvars64.bat`" >nul`r`n$cl" -Encoding Default
    & cmd /c $bat
    Check 'FakeGame build'
    & $DotNet test "$root\tests\HutaoLauncher.Core.Tests\HutaoLauncher.Core.Tests.csproj" -c Release
    Check 'Tests'
}

if ($Publish) {
    $app = "$out\publish\HutaoLauncher"
    if (Test-Path $app) { Remove-Item $app -Recurse -Force }
    & $DotNet publish "$root\src\HutaoLauncher\HutaoLauncher.csproj" -c Release -r win-x64 -o $app
    Check 'Publish'
    # The updater only touches files in this list, so files added by the user are kept
    $files = Get-ChildItem $app -Recurse -File | ForEach-Object { $_.FullName.Substring($app.Length + 1).Replace('\', '/') }
    [IO.File]::WriteAllLines("$app\files.txt", [string[]]$files)

    if ($Installer) {
        $iscc = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
        if (-not (Test-Path $iscc)) { throw 'Inno Setup 6 is required' }
        $version = ([xml](Get-Content "$root\Directory.Build.props")).SelectSingleNode('//Version').InnerText
        & $iscc /Qp "/DAppVersion=$version" "$root\installer\HutaoLauncher.iss"
        Check 'Installer build'
        & $DotNet build "$root\installer\HutaoLauncher.Setup\HutaoLauncher.Setup.csproj" -c Release "-p:Payload=$out\obj\setup\package.exe" -o "$out\obj\setup\ui"
        Check 'Installer UI build'
        Copy-Item "$out\obj\setup\ui\HutaoLauncher.Setup.exe" "$out\HutaoLauncher-$version-Setup.exe" -Force
    }
}

# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.4
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output, [string]$Revision='HEAD',
      [ValidateSet('A','B','Cmotion')][string[]]$Fixtures=@('A','B','Cmotion'),
      [ValidateRange(1,5)][int]$Pairs=5)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
if (Get-Process KNE -ErrorAction SilentlyContinue) { throw 'Close KNE first' }
if (!$IsWindows -or $env:DOTNET_STARTUP_HOOKS -or $env:KNE_PROBE -or $env:KNE_PLAYER_PRESENTATION) {
    throw 'Use an isolated Windows shell with the default player'
}
$repo=(Resolve-Path "$PSScriptRoot/../../..").Path
$sha=git -C $repo rev-parse --verify --end-of-options "$Revision^{commit}"
$root=(New-Item -ItemType Directory -Path $Output).FullName
git -C $repo archive -o "$root/source.zip" $sha src LICENSE LICENSE-EXCEPTION
[IO.Compression.ZipFile]::ExtractToDirectory("$root/source.zip","$root/tree")
$src="$root/tree/src"
$bench="$src/tools/Kne.Baseline"

# Only instrument a fresh archive. Keep settings, MRU, slot and persistent
# directories out of the signed-in user's profile, including child processes.
function Set-ProbeAnchor($file,$anchor,$replacement) {
    $source=[IO.File]::ReadAllText($file)
    if ($source.IndexOf($anchor,[StringComparison]::Ordinal) -lt 0 -or
        $source.IndexOf($anchor,[StringComparison]::Ordinal) -ne $source.LastIndexOf($anchor,[StringComparison]::Ordinal)) {
        throw "Unexpected source in $file"
    }
    [IO.File]::WriteAllText($file,$source.Replace($anchor,$replacement))
}
$anchor='Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)'
$profilePath='(Environment.GetEnvironmentVariable("KNE_REFERENCE_HOME") ?? throw new InvalidOperationException("Missing reference profile"))'
foreach ($file in 'Infrastructure/UserSettings.cs','Runtime/State/GameCheckpoint.cs','Runtime/State/GameSystemServices.cs',
                  'Editor/Blocks/BlockLibraryPreferences.cs','Editor/Script/SpeakerColorPicker.xaml.cs','Editor/Workspace/MainWindow.Help.cs') {
    Set-ProbeAnchor "$src/KNE/$file" $anchor $profilePath
}
$standalone="$src/KNE/Player/StandalonePlayer.cs"
$content=[IO.File]::ReadAllText($standalone)
if ($content.Split($anchor,[StringSplitOptions]::None).Length -ne 3) { throw 'Standalone profile changed' }
[IO.File]::WriteAllText($standalone,$content.Replace($anchor,$profilePath))

# In the historical benchmark "repeat" inherits the previous game's data.
# For A/A use identical durations and fresh inputs in both consecutive processes.
Set-ProbeAnchor "$bench/Program.cs" 'info.WorkingDirectory = Path.GetDirectoryName(info.FileName)!;' @'
if (cache == "repeat")
                    {
                        if (role == "export")
                        {
                            string saves = Path.Combine(Path.GetDirectoryName(executable)!, "saves");
                            if (Directory.Exists(saves)) Directory.Move(saves, saves + "-mid-" + pair);
                        }
                        else
                        {
                            project += "-repeat";
                            if (Prepare(id, project) != hash) throw new InvalidDataException(id);
                        }
                    }
                    info.Environment["KNE_REFERENCE_HOME"] = Path.Combine(dir, "profile");
                    info.WorkingDirectory = Path.GetDirectoryName(info.FileName)!;
'@
Set-ProbeAnchor "$bench/Program.cs" 'cache == "first" ? "0" : args[4]' 'args[4]'
# Keep the idle probe short. The motion sample still covers ten seconds.
Set-ProbeAnchor "$bench/StartupHook.cs" 'await Task.Delay(Seconds * 1000);' 'await Task.Delay(phase == "idle" ? 1000 : Seconds * 1000);'

$oldHome=$env:KNE_REFERENCE_HOME
$oldCapture=$env:KNE_WGC_ALL
Push-Location $src
try {
    $env:KNE_REFERENCE_HOME="$root/build-profile"
    $env:KNE_WGC_ALL='1'
    $machine=[ordered]@{
        revision=$sha
        sdk=dotnet --version
        os=[Environment]::OSVersion.Version.ToString()
        cpu=(Get-CimInstance Win32_Processor).Name
        gpu=@(Get-CimInstance Win32_VideoController | Select-Object Name,DriverVersion,CurrentHorizontalResolution,CurrentVerticalResolution,CurrentRefreshRate)
        power=powercfg /GETACTIVESCHEME
        manifest=(Get-FileHash KNE.Tests/Compatibility/SHA256SUMS).Hash
        profile='isolated per launch'
        configuration='Release x64'
        pairs=$Pairs
        fixtures=$Fixtures
    }
    $machine | ConvertTo-Json -Depth 4 | Set-Content "$root/machine.json"
    & "$bench/Build.ps1" *> "$root/build.log"
    foreach ($fixture in $Fixtures) {
        $seconds=if ($fixture -eq 'Cmotion') { 10 } else { 0 }
        & "$bench/bin/Release/net11.0-windows/Kne.Baseline.exe" "$root/$fixture" $fixture 'export,vm' $Pairs $seconds
    }
    $series=$Fixtures | ForEach-Object { "$root/$_" }
    dotnet run --file "$bench/Report.cs" -- $sha "$root/report" @series
} finally {
    Pop-Location
    $env:KNE_REFERENCE_HOME=$oldHome
    $env:KNE_WGC_ALL=$oldCapture
}

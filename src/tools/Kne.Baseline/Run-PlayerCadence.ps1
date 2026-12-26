# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
# Use a dedicated interactive Windows PowerShell process and an idle desktop.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output, [Parameter(Mandatory)][string]$PresentMon,
    [switch]$PhaseOnly, [switch]$ReversePhase, [switch]$HoldSample, [switch]$SwitchStudy)
$ErrorActionPreference = 'Stop'
if ($SwitchStudy -and $PhaseOnly) { throw 'SwitchStudy and PhaseOnly are separate experiments' }
if (($ReversePhase -or $HoldSample) -and !$PhaseOnly) { throw 'ReversePhase and HoldSample require PhaseOnly' }
if ($env:DOTNET_STARTUP_HOOKS -or $env:VK_INSTANCE_LAYERS -or $env:VK_LOADER_LAYERS_ENABLE -or
    $env:SDL_VIDEO_DRIVER -or $env:SDL_VULKAN_LIBRARY -or (Get-Process KNE -ErrorAction SilentlyContinue)) {
    throw 'Use an idle desktop with default drivers'
}
$pm = (Resolve-Path -LiteralPath $PresentMon).Path
if ((Get-FileHash -LiteralPath $pm).Hash -ne '809c339627136cb618b1c702a330045614d90bed42a9a4c74f0d817d8142845a') {
    throw 'Expected PresentMon-2.6.1-x64.exe from GameTechDev/PresentMon'
}
$dir = (New-Item $Output -ItemType Directory).FullName
$env:KNE_GPU_TEST = '1'
$env:KNE_TEST_PROFILE = 'GPU'
$env:KNE_PLAYTEST_OBSERVER = $null
$env:KNE_MOTION_DIALOGUE = $null
$tests = "$PSScriptRoot/../../KNE.Tests"
$settings = '-p:KneLidaraPlaytest=true','-p:KneLidaraExport=true'
dotnet build $tests -c Release @settings -p:NuGetAudit=false
if ($LASTEXITCODE) { throw 'Build failed' }

# Repeat 60 FPS in reverse order. Bracket the two boundary tests with
# these controls. Use the same SDL window, diagnostics and driver policy.
$env:KNE_PRESENTMON = $pm
$env:KNE_WAKE_PROFILE = 'baseline'
$env:KNE_PHASE_TRACE = if ($PhaseOnly) { '1' }
$env:KNE_HOLD_SAMPLE = if ($HoldSample) { '1' }
$env:KNE_TRACK_SWITCH = $null
$env:KNE_COVER_PLAYER = $null
if ($SwitchStudy) {
    # ABBA order within each condition. The popup lives in the test host,
    # and only Focus and its silent repeat activate it over the player.
    $env:KNE_TRACK_SWITCH = '1'
    $env:KNE_PHASE_TRACE = '1'
    $env:KNE_CADENCE_FPS = '60'
    $env:KNE_MOTION_SECONDS = '16'
    foreach ($condition in 'Passive','Cover','Focus','Silent') {
        $env:KNE_COVER_PLAYER = switch ($condition) { 'Cover' { '1' } 'Focus' { 'focus' } 'Silent' { 'silent' } }
        foreach ($sample in 'dwm1','own1','own2','dwm2') {
            $clock = $sample.Substring(0,3)
            $env:KNE_CADENCE = "FIFO-$clock"
            $name = if ($condition -eq 'Passive') { $sample } else { "$clock$condition$($sample[3])" }
            $env:KNE_MOTION = "$dir/$name"
            Write-Output "Running $name"
            dotnet test $tests -c Release @settings --no-build --filter FullyQualifiedName~LidaraLaunchTests.LiveVulkanMotion
            if ($LASTEXITCODE) { throw "Player switch test failed for $name" }
        }
    }
    & "$PSScriptRoot/Measure-PlayerSwitches.ps1" -Source $dir -Output "$dir/report" -Archive
    return
}
foreach ($block in '60a','30a','144a','60b') {
    if ($PhaseOnly -and $block -ne '60a') { continue }
    $order = 'FIFO-dwm','FIFO-own','MAILBOX-own','MAILBOX-dwm'
    if ($ReversePhase -or $block -in '30a','60b') { [array]::Reverse($order) }
    $env:KNE_CADENCE_FPS = $block.TrimEnd([char[]]'ab')
    $env:KNE_MOTION_SECONDS = if ($block.StartsWith('60')) { '16' } else { '10' }
    foreach ($mode in $order) {
        if ($PhaseOnly -and $mode.StartsWith('MAILBOX')) { continue }
        $env:KNE_CADENCE = $mode
        $name = "$block-$mode"
        $env:KNE_MOTION = "$dir/$name"
        Write-Output "Running $name"
        dotnet test $tests -c Release @settings --no-build --filter FullyQualifiedName~LidaraLaunchTests.LiveVulkanMotion
        if ($LASTEXITCODE) { throw "Player cadence failed for $name" }
    }
}
& "$PSScriptRoot/Measure-PlayerCadence.ps1" -Source $dir -Output "$dir/report" -Archive -PhaseOnly:$PhaseOnly

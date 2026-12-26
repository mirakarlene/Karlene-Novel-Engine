# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
# Use a dedicated interactive Windows PowerShell process and an idle desktop.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output, [Parameter(Mandatory)][string]$PresentMon)
$ErrorActionPreference = 'Stop'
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
dotnet build $tests -c Release @settings
if ($LASTEXITCODE) { throw 'Build failed' }

# Reverse order for the second pair. No WGC and no system VRR changes.
foreach ($name in 'timing1','wake1','wake2','timing2','longwake','lean1','lean2','baseline1','baseline2') {
    $env:KNE_MOTION = "$dir/$name"
    $env:KNE_MOTION_SECONDS = if ($name -eq 'longwake') { '65' } elseif ($name -like 'lean*') { '38' } else { '32' }
    $env:KNE_PRESENTMON = if ($name -ne 'longwake') { $pm }
    $env:KNE_WAKE_PROFILE = if ($name -like 'lean*') { 'lean' }
        elseif ($name -like 'timing*') { 'timing' }
        elseif ($name -like 'baseline*') { 'baseline' }
        else { 'wake' }
    dotnet test $tests -c Release @settings --no-build --filter FullyQualifiedName~LidaraLaunchTests.LiveVulkanMotion
    if ($LASTEXITCODE) { throw "Player wake failed for $name" }
}
& "$PSScriptRoot/Measure-PlayerWake.ps1" -Source $dir -Output "$dir/report" -Archive

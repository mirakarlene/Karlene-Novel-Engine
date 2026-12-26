# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
# One recording per invocation, on an idle interactive desktop. Run
# before/return/verboseBefore on the reference sources and after/repeat on the candidate.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output,
    [Parameter(Mandatory)][ValidateSet('before','after','repeat','return','motion','verboseBefore','verboseAfter')][string]$Name,
    [Parameter(Mandatory)][string]$PresentMon)
$ErrorActionPreference = 'Stop'
if ($env:DOTNET_STARTUP_HOOKS -or $env:VK_INSTANCE_LAYERS -or $env:VK_LOADER_LAYERS_ENABLE -or
    $env:SDL_VIDEO_DRIVER -or $env:SDL_VULKAN_LIBRARY -or (Get-Process KNE -ErrorAction SilentlyContinue)) {
    throw 'Use an idle desktop with default drivers'
}
$pm = (Resolve-Path -LiteralPath $PresentMon).Path
if ((Get-FileHash -LiteralPath $pm).Hash -ne '809c339627136cb618b1c702a330045614d90bed42a9a4c74f0d817d8142845a') {
    throw 'Expected PresentMon-2.6.1-x64.exe from GameTechDev/PresentMon'
}
if (!(Test-Path -LiteralPath $Output)) { [void](New-Item $Output -ItemType Directory) }
$dest = Join-Path (Resolve-Path -LiteralPath $Output).Path $Name
if (Test-Path -LiteralPath $dest) { throw 'Use a fresh recording directory' }
$env:KNE_GPU_TEST = '1'
$env:KNE_TEST_PROFILE = 'GPU'
$env:KNE_PLAYTEST_OBSERVER = $null
$env:KNE_MOTION_DIALOGUE = $null
# Measure visible changes separately from the pacing comparison.
if ($Name -eq 'motion') {
    $env:KNE_PLAYTEST_OBSERVER = (Resolve-Path "$PSScriptRoot/bin/Release/net11.0-windows/Observe.exe").Path
    $env:KNE_MOTION_DIALOGUE = '1'
    $env:KNE_WGC_ALL = '1'
}
$env:KNE_MOTION = $dest
$env:KNE_MOTION_SECONDS = '90'
$env:KNE_PRESENTMON = $pm
$env:KNE_WAKE_PROFILE = if ($Name -like 'verbose*') { 'alloc-full' } else { 'alloc' }
dotnet test "$PSScriptRoot/../../KNE.Tests" -c Release -p:KneLidaraPlaytest=true -p:KneLidaraExport=true --filter FullyQualifiedName~LidaraLaunchTests.LiveVulkanMotion
if ($LASTEXITCODE -or !(Test-Path "$dest/wake.csv")) { throw "Player allocations failed for $Name" }

# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
# Run in a separate interactive Windows PowerShell process.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output, [Parameter(Mandatory)][string]$PresentMon)
$ErrorActionPreference = 'Stop'
if ($env:DOTNET_STARTUP_HOOKS -or $env:VK_INSTANCE_LAYERS -or $env:VK_LOADER_LAYERS_ENABLE -or
    $env:SDL_VIDEO_DRIVER -or $env:SDL_VULKAN_LIBRARY -or (Get-Process KNE -ErrorAction SilentlyContinue)) {
    throw 'Use an idle desktop with default drivers'
}
$pm = (Resolve-Path -LiteralPath $PresentMon).Path
# Pin the CLI and its v1 QPC schema. No downloads or elevation in this runner.
if ((Get-FileHash -LiteralPath $pm).Hash -ne '809c339627136cb618b1c702a330045614d90bed42a9a4c74f0d817d8142845a') {
    throw 'Expected PresentMon-2.6.1-x64.exe from GameTechDev/PresentMon'
}
$observer = (Resolve-Path "$PSScriptRoot/bin/Release/net11.0-windows/Observe.exe").Path
$dir = (New-Item $Output -ItemType Directory).FullName
$env:KNE_GPU_TEST = '1'
$env:KNE_TEST_PROFILE = 'GPU'
$env:KNE_WGC_ALL = '1'
$tests = "$PSScriptRoot/../../KNE.Tests"
$settings = '-p:KneLidaraPlaytest=true','-p:KneLidaraExport=true'
dotnet build $tests -c Release @settings
if ($LASTEXITCODE) { throw 'Build failed' }
foreach ($name in 'plain','capture','second','noetw','dialogue','control','repeat') {
    $env:KNE_MOTION = "$dir/$name"
    $env:KNE_MOTION_SECONDS = if ($name -in 'plain','capture') { '90' } else { '30' }
    $env:KNE_PRESENTMON = if ($name -ne 'noetw') { $pm }
    $env:KNE_PLAYTEST_OBSERVER = if ($name -in 'capture','dialogue','repeat') { $observer }
    $env:KNE_MOTION_DIALOGUE = if ($name -in 'dialogue','repeat') { '1' }
    dotnet test $tests -c Release @settings --no-build --filter FullyQualifiedName~LidaraLaunchTests.LiveVulkanMotion
    if ($LASTEXITCODE) { throw "Player motion failed for $name" }
}
& "$PSScriptRoot/Measure-PlayerPresentation.ps1" -Source $dir -Output "$dir/report" -Archive

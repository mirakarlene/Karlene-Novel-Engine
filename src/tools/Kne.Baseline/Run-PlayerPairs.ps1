# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
# Use a dedicated interactive PowerShell process. Do not mix with GPU tests.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output,
    [ValidateSet('A-min','A-full')][string]$Project = 'A-min',
    [ValidateSet('editor','export')][string[]]$Roles = @('editor','export'))
$ErrorActionPreference = 'Stop'
if ($env:DOTNET_STARTUP_HOOKS -or $env:VK_INSTANCE_LAYERS -or $env:VK_LOADER_LAYERS_ENABLE -or
    $env:SDL_VIDEO_DRIVER -or $env:SDL_VULKAN_LIBRARY -or (Get-Process KNE -ErrorAction SilentlyContinue)) {
    throw 'Use an idle desktop with default drivers'
}
$dir = (New-Item $Output -ItemType Directory).FullName
$env:KNE_GPU_TEST = '1'
$env:KNE_TEST_PROFILE = 'GPU'
$env:KNE_PLAYTEST_OBSERVER = (Resolve-Path "$PSScriptRoot/bin/Release/net11.0-windows/Observe.exe").Path
$env:KNE_WGC_ALL = '1'
$env:KNE_PAIR_PROJECT = $Project
$env:KNE_PAIR_PILOT = '0'
$tests = "$PSScriptRoot/../../KNE.Tests"
$settings = '-p:KneLidaraPlaytest=true','-p:KneLidaraExport=true'
dotnet build $tests -c Release @settings
if ($LASTEXITCODE) { throw 'Build failed' }
foreach ($role in $Roles) {
    $env:KNE_PAIR_ROLE = $role
    $env:KNE_PAIRS = "$dir/$role"
    dotnet test $tests -c Release @settings --no-build --filter FullyQualifiedName~LidaraLaunchTests.PlayerPairs
    if ($LASTEXITCODE) { throw "Player series failed for $role" }
    & "$PSScriptRoot/Measure-PlayerPairs.ps1" -Source "$dir/$role" -Output "$dir/$role-report"
}

# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output, [Parameter(Mandatory)][string]$PresentMon,
    [ValidateRange(1,6)][int]$Rounds=4, [ValidateRange(4,30)][int]$Seconds=6,
    [switch]$Startup, [ValidateRange(0,15)][int]$Adapter=0)
$ErrorActionPreference='Stop'
if ($env:VK_INSTANCE_LAYERS -or $env:VK_LOADER_LAYERS_ENABLE -or $env:DOTNET_STARTUP_HOOKS -or
    (Get-Process KNE -ErrorAction SilentlyContinue)) { throw 'Use an idle desktop without forced layers or hooks' }
$dir=(New-Item $Output -ItemType Directory).FullName
$env:KNE_BUDGET_PM=(Resolve-Path -LiteralPath $PresentMon).Path
$tests="$PSScriptRoot/../../KNE.Tests"
foreach ($project in "$PSScriptRoot/../Kne.GraphicsPrototype/WindowProbe",$tests) {
    dotnet build $project -c Release -p:NuGetAudit=false
    if ($LASTEXITCODE) { throw "Build failed $project" }
}
$env:KNE_GPU_TEST='1'
$env:KNE_TEST_PROFILE='GPU'
$env:KNE_BUDGET_UI='lidara'
$env:KNE_BUDGET_API='vk'
$env:KNE_BUDGET_SECONDS="$Seconds"
foreach ($variable in 'OBSERVER','STAMP','CLOCK','COLD','IMAGES','JIT','FIRST','ADAPTER') {
    [Environment]::SetEnvironmentVariable("KNE_BUDGET_$variable",$null)
}
function Invoke-GpuRoute([string]$name) {
    $env:KNE_BUDGET=(New-Item "$dir/$name" -ItemType Directory).FullName
    $env:KNE_BUDGET_TEXTURES=if ($name -ne 'reference') { 'large' }
    $env:KNE_BUDGET_PASSES=if (!$Startup -and $name -notmatch 'control') { '1' }
    if ($Startup) {
        $env:KNE_BUDGET_ADAPTER="$Adapter"
        $env:KNE_BUDGET_FIRST=if ($name -match 'preload') { 'game/lines.kneshader' }
    }
    $env:KNE_BUDGET_BATCH=if ($name -match 'batch') { '1' }
    Write-Output "Running $name"
    dotnet test $tests -c Release --no-build --filter 'FullyQualifiedName=KNE.Tests.Phase6.LiveGraphicsTests.MeasurePlayer'
    if ($LASTEXITCODE -or !(Test-Path "$dir/$name/vk/present.csv")) { throw "Failure in $name" }
}
# Compare the existing two timestamps against per-pass markers. Reverse
# upload order between rounds to limit bias from startup and GPU clocks.
if (!$Startup) { Invoke-GpuRoute reference }
foreach ($round in 1..$Rounds) {
    $order='control','separate','batch'
    if ($Startup) { $order='control','preload' }
    if ($round % 2 -eq 0) { [array]::Reverse($order) }
    foreach ($case in $order) { Invoke-GpuRoute "$round-$case" }
}
& "$PSScriptRoot/Measure-PlayerGpu.ps1" -Source $dir -Output "$dir/report" -Archive -Startup:$Startup

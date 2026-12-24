# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Run in a fresh PowerShell 7 process on an interactive Windows x64 desktop.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output, [switch]$Observe, [string]$SdkBin = "$env:VULKAN_SDK/Bin")
$ErrorActionPreference = 'Stop'
if (!$IsWindows -or [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'X64') { throw 'Windows x64 required' }
if (Test-Path -LiteralPath $Output) { throw 'Choose a new directory' }
if ($env:VK_INSTANCE_LAYERS -or $env:VK_LOADER_LAYERS_ENABLE) { throw 'Remove forced Vulkan layers for timing' }
$root = (New-Item -ItemType Directory -Path $Output).FullName
& "$PSScriptRoot/Build-Probe.ps1" -Root $root -SdkBin $SdkBin -BaseOnly
$probe = "$PSScriptRoot/bin/Release/net11.0/Kne.GraphicsPrototype.WindowProbe.dll"

$env:VK_LAYER_PATH = (Resolve-Path $SdkBin).Path
$env:VK_LAYER_VALIDATE_SYNC = '1'
$env:VK_LAYER_DEBUG_ACTION = 'VK_DBG_LAYER_ACTION_LOG_MSG'
$env:VK_LAYER_REPORT_FLAGS = 'warn,error,perf,info'
if ($Observe) {
    $env:KNE_LIVE_OBSERVER = (Resolve-Path "$PSScriptRoot/../../Kne.Baseline/bin/Release/net11.0-windows/Observe.exe").Path
}
$env:KNE_UI_REFERENCES = (Resolve-Path "$PSScriptRoot/../../../../docs/architecture/phase-7/references").Path
$env:KNE_LIVE_PROBE = $root
try {
    dotnet test "$PSScriptRoot/../../../KNE.Tests/KNE.Tests.csproj" -c Release --filter 'FullyQualifiedName~Phase6.LiveGraphicsTests'
    if ($LASTEXITCODE) { throw 'Live transport failed' }
} finally {
    Remove-Item Env:KNE_LIVE_PROBE,Env:KNE_UI_REFERENCES
    if ($Observe) { Remove-Item Env:KNE_LIVE_OBSERVER }
}

foreach ($mode in 'vk','gl','auto','reserve') {
    $hostReport = Get-Content "$root/$mode/transport.json" -Raw | ConvertFrom-Json
    $gpu = Get-Content "$root/$mode/live.json" -Raw | ConvertFrom-Json
    $expected = switch ($mode) { 'vk' { 'VVVV' } 'gl' { 'OOOO' } 'auto' { 'VVVVO' } 'reserve' { 'VO' } }
    $actual = ($gpu.Attempts | Where-Object Stage -eq 'begin' | ForEach-Object { $_.Api.Substring(0,1) }) -join ''
    if ($actual -ne $expected -or !$gpu.Balanced -or $hostReport.commands -ne 10 -or
        $hostReport.workerCount -ne 1 -or !$hostReport.workerExited -or !$hostReport.clientExited -or
        $gpu.pictures -ne 13 -or $gpu.reads -ne 41 -or $gpu.effects.Count -ne 10 -or
        $gpu.deliveries.Count -ne 13 -or !$gpu.deliveries[-1].menu) { throw "$mode incomplete run $actual" }
    if (($gpu.effects -join '|') -ne 'Clear|None|None|SyncScreen|SyncScreen|SyncScreen|None|Clear, SyncScreen|None|Clear') {
        throw "$mode wrong one-shot events"
    }
    if ((Get-FileHash "$root/$mode/commands.json").Hash -ne (Get-FileHash "$root/vk/commands.json").Hash) {
        throw "$mode different draw commands"
    }
    if ($Observe -and @($gpu.repairs | Where-Object { !$_.visibleMs -or $_.visibleMs -le $_.attachMs }).Count) {
        throw "$mode missing visible replay"
    }
    $client = Get-Content "$root/ui-$mode/transport.json" -Raw | ConvertFrom-Json
    $controls = Get-Content "$root/ui-$mode/controls.json" -Raw | ConvertFrom-Json
    $actions = 'start|advance|advance|tick 2|choose 3|submit|submit|tick 0.1|advance|advance|tick 0.5|advance|advance|choose 2|choose 5|advance|advance|advance|advance|advance|advance|advance|advance|advance|advance|save_slot|advance|rollback|advance|load_slot|advance|advance|start|advance|advance|tick 10'
    if ($client.commands -ne 36 -or $client.workerCount -ne 2 -or !$client.workerExited -or !$client.clientExited -or
        $client.preview -ne 'local' -or ($controls.actions -join '|') -ne $actions -or !$controls.replay -or
        !$controls.Balanced -or $controls.frames -ne 112 -or ($controls.captures | Sort-Object -Unique).Count -ne 112) {
        throw "$mode incomplete UI session"
    }
    foreach ($role in 'player','preview') {
        $route = ($controls.$role | Where-Object Stage -eq 'begin' | ForEach-Object { $_.Api.Substring(0,1) }) -join ''
        $wanted = switch ($mode) { 'vk' { 'V' } 'gl' { 'O' } 'auto' { 'V' } 'reserve' { 'VO' } }
        if ($route -ne $wanted) { throw "$mode unexpected UI route $role $route" }
    }
    if ((Get-FileHash "$root/ui-$mode/pages/controls.csv").Hash -ne (Get-FileHash "$root/ui-vk/pages/controls.csv").Hash) {
        throw "$mode different control geometry or hit tests"
    }
    "$mode passed"
}

$rejected = Get-Content "$root/both/transport.json" -Raw | ConvertFrom-Json
if (!$rejected.clientExited -or $rejected.commands -or $rejected.workerCount) { throw 'Started game before route selection' }
dotnet $probe compare-live $root | Tee-Object "$root/comparison.txt"
if ($LASTEXITCODE) { throw 'Different live pixels' }

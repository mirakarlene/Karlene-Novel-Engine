# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Compare interleaved commands, fault recovery and reveal, separate from performance runs.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output, [string]$SdkBin = "$env:VULKAN_SDK/Bin")
$ErrorActionPreference = 'Stop'
$root = (New-Item -ItemType Directory -Path $Output).FullName
& "$PSScriptRoot/Build-Probe.ps1" -Root $root -SdkBin $SdkBin
$env:VK_LAYER_PATH = (Resolve-Path $SdkBin).Path
$env:VK_LAYER_VALIDATE_SYNC = '1'
$env:VK_LAYER_DEBUG_ACTION = 'VK_DBG_LAYER_ACTION_LOG_MSG'
$env:VK_LAYER_LOG_FILENAME = 'stdout'
$env:VK_LAYER_REPORT_FLAGS = 'warn,error,perf,info'
$probe = "$PSScriptRoot/bin/Release/net11.0/Kne.GraphicsPrototype.WindowProbe.dll"
foreach ($api in 'vk','gl') {
    $log = "$root/$api.log"
    dotnet $probe typecheck $api $root *> $log
    if ($LASTEXITCODE -or (Select-String -Path $log -Pattern 'Validation (Error|Warning|Performance)|VUID-|SYNC-HAZARD')) {
        Get-Content $log -Tail 15
        throw "Failed typography probe $api"
    }
    if ($api -eq 'vk' -and !(Select-String -Path $log -Pattern 'Synchronization')) { throw 'Missing validation' }
    $summary = Select-String -Path $log -Pattern '^typecheck '
    if (!$summary) { throw 'Missing typecheck' }
    $summary.Line | Tee-Object "$root/summary.txt" -Append
}

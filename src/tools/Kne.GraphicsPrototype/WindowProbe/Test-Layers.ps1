# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Compare layer pixels and window clocks, separate from performance runs.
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
$reference = (Resolve-Path "$PSScriptRoot/../../../../docs/architecture/phase-6/references/1280").Path
foreach ($sync in 'sync','free') {
    foreach ($api in 'vk','gl') {
        $log = "$root/$api-$sync.log"
        dotnet $probe layers $api $root $reference $sync *> $log
        if ($LASTEXITCODE -or (Select-String -Path $log -Pattern 'Validation Error|VUID-|SYNC-HAZARD')) {
            Get-Content $log -Tail 10
            throw "Failed layer probe $api $sync"
        }
        if ($api -eq 'vk' -and !(Select-String -Path $log -Pattern 'Synchronization')) {
            throw 'Missing Vulkan synchronization validation'
        }
        $summary = Select-String -Path $log -Pattern '^layers .* extra=0 idle=0/120$'
        if (!$summary) { throw 'Missing layer results' }
        $summary.Line | Tee-Object "$root/summary.txt" -Append
    }
}
$frames = foreach ($route in 'gl-sync','vk-free','gl-free') {
    $rows = Import-Csv -LiteralPath "$root/$route/pixels.csv"
    if ($rows.Count -ne 15) { throw "Incomplete comparison for $route" }
    $rows
}
$frames | Export-Csv "$root/pixels.csv"

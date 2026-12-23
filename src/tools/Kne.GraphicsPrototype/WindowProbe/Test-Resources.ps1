# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Resource lifetime and diagnostic pixels, separate from performance runs.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output, [ValidateRange(1,5)][int]$Rounds = 1, [string]$SdkBin = "$env:VULKAN_SDK/Bin")
$ErrorActionPreference = 'Stop'
$root = (New-Item -ItemType Directory -Path $Output).FullName
& "$PSScriptRoot/Build-Probe.ps1" -Root $root -SdkBin $SdkBin
$env:VK_LAYER_PATH = (Resolve-Path $SdkBin).Path
$env:VK_LAYER_VALIDATE_SYNC = '1'
$env:VK_LAYER_DEBUG_ACTION = 'VK_DBG_LAYER_ACTION_LOG_MSG'
$env:VK_LAYER_LOG_FILENAME = 'stdout'
$env:VK_LAYER_REPORT_FLAGS = 'warn,error,perf,info'
$probe = "$PSScriptRoot/bin/Release/net11.0/Kne.GraphicsPrototype.WindowProbe.dll"
foreach ($round in 1..$Rounds) {
    $dir = (New-Item -ItemType Directory -Path "$root/$round").FullName
    Copy-Item "$root/Scene.frag","$root/vert.spv","$root/frag.spv" -Destination $dir
    $order = @('vk','exact','gl')
    if ($round % 2 -eq 0) { [array]::Reverse($order) }
    foreach ($api in $order) {
        dotnet $probe resources $api $dir "$PSScriptRoot/ResourceLimits.json" *> "$dir/$api.log"
        if ($LASTEXITCODE -or (Select-String -Path "$dir/$api.log" -Pattern 'Validation Error|VUID-|SYNC-HAZARD')) {
            Get-Content "$dir/$api.log" -Tail 10
            throw "Failed resource probe $api"
        }
        if ($api -ne 'gl' -and !(Select-String -Path "$dir/$api.log" -Pattern 'Synchronization')) {
            throw "Missing validation for $api"
        }
        $points = Get-Content "$dir/$api/resources.json" -Raw | ConvertFrom-Json
        $points | Select-Object point,Reads,Decodes,Reserved,@{n='GPU';e={$_.Stats.Textures}},@{n='Targets';e={$_.Stats.Targets}},@{n='Reused';e={$_.Stats.TargetHits}} | Format-Table
    }
}

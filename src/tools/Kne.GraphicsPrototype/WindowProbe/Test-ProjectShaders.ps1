# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Only the base scene pipeline uses SDK tools, before the player starts.
[CmdletBinding()]
param([ValidateRange(1,20)][int]$Pairs = 5, [Parameter(Mandatory)][string]$Output, [string]$SdkBin = "$env:VULKAN_SDK/Bin")
$ErrorActionPreference = 'Stop'
$root = (New-Item -ItemType Directory -Path $Output).FullName
& "$PSScriptRoot/Build-Probe.ps1" -Root $root -SdkBin $SdkBin -BaseOnly
$env:VK_LAYER_PATH = (Resolve-Path $SdkBin).Path
$env:VK_LAYER_VALIDATE_SYNC = '1'
$env:VK_LAYER_DEBUG_ACTION = 'VK_DBG_LAYER_ACTION_LOG_MSG'
$env:VK_LAYER_LOG_FILENAME = 'stdout'
$env:VK_LAYER_REPORT_FLAGS = 'warn,error,perf,info'
$probe = "$PSScriptRoot/bin/Release/net11.0/Kne.GraphicsPrototype.WindowProbe.dll"
foreach ($api in 'vk','gl') {
    $log = "$root/$api.log"
    dotnet $probe graphs $api $root "$PSScriptRoot/../../../../docs/architecture/phase-6/references/1280" *> $log
    if ($LASTEXITCODE -or (Select-String -Path $log -Pattern 'Validation (Error|Warning|Performance)|VUID-|SYNC-HAZARD')) {
        Get-Content $log -Tail 15
        throw "Failed graph probe $api"
    }
    if ($api -eq 'vk' -and !(Select-String -Path $log -Pattern 'Synchronization')) { throw 'Missing validation' }
    $summary = Select-String -Path $log -Pattern '^graphs '
    if (!$summary) { throw 'Missing graphs' }
    $summary.Line | Tee-Object "$root/summary.txt" -Append
}

# A fresh process sees only the two prebuilt base shaders, no developer
# tools or validation layers. Preserve the environment of the calling shell
# by invoking this script with pwsh -File.
$standalone = (New-Item -ItemType Directory "$root/standalone").FullName
Copy-Item "$root/vert.spv","$root/frag.spv" $standalone
$env:PATH = (($env:PATH -split ';') | Where-Object {
    $_ -and !(Test-Path (Join-Path $_ 'glslangValidator.exe')) -and !(Test-Path (Join-Path $_ 'spirv-val.exe'))
}) -join ';'
$env:VULKAN_SDK = $null
$env:VK_LAYER_PATH = $null
$env:VK_LAYER_VALIDATE_SYNC = $null
if (Get-Command glslangValidator,spirv-val -ErrorAction SilentlyContinue) { throw 'SDK still visible' }
$rows = foreach ($pair in 1..$Pairs) {
    $order = if ($pair % 2) { 'vk','gl' } else { 'gl','vk' }
    foreach ($api in $order) {
        $log = "$standalone/$pair-$api.log"
        dotnet $probe graphs $api $standalone "$PSScriptRoot/../../../../docs/architecture/phase-6/references/1280" measure *> $log
        if ($LASTEXITCODE) { Get-Content $log -Tail 14; throw "Standalone $api" }
        $samples = Select-String -Path $log -Pattern '^sample (\w+) graph=([\d.]+) sksl=([\d.]+) total=([\d.]+) builds=(\d+) sinceEntry=([\d.]+)$'
        if ($samples.Count -ne 4) { throw "Incomplete samples in $log" }
        foreach ($sample in $samples) {
            $g = $sample.Matches[0].Groups
            [pscustomobject]@{ Pair=$pair; API=$api; Step=$g[1].Value; GraphMs=$g[2].Value; SkSLMs=$g[3].Value
                TotalMs=$g[4].Value; Compilations=$g[5].Value; SinceEntryMs=$g[6].Value }
        }
    }
}
$rows | Export-Csv "$root/samples.csv"

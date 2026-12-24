# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Only the base scene pipeline uses SDK tools, before the player starts.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output, [string]$SdkBin = "$env:VULKAN_SDK/Bin",
      [switch]$RequireWpfParity)
$ErrorActionPreference = 'Stop'
$root = (New-Item -ItemType Directory -Path $Output).FullName
& "$PSScriptRoot/Build-Probe.ps1" -Root $root -SdkBin $SdkBin -BaseOnly
$env:VK_LAYER_PATH = (Resolve-Path $SdkBin).Path
$env:VK_LAYER_VALIDATE_SYNC = '1'
$env:VK_LAYER_DEBUG_ACTION = 'VK_DBG_LAYER_ACTION_LOG_MSG'
$env:VK_LAYER_LOG_FILENAME = 'stdout'
$env:VK_LAYER_REPORT_FLAGS = 'warn,error,perf,info'
$probe = "$PSScriptRoot/bin/Release/net11.0/Kne.GraphicsPrototype.WindowProbe.dll"
$failed = 0
foreach ($api in 'vk','gl','auto','reserve') {
    $log = "$root/$api.log"
    dotnet $probe ui $api $root "$PSScriptRoot/../../../../docs/architecture/phase-6/references/1280" *> $log
    if ($LASTEXITCODE -or (Select-String -Path $log -Pattern 'Validation (Error|Warning|Performance)|VUID-|SYNC-HAZARD')) {
        Get-Content $log -Tail 15
        throw "Failed UI probe $api"
    }
    if ($api -in 'vk','auto' -and !(Select-String -Path $log -Pattern 'Synchronization')) { throw 'Missing validation' }
    $summary = Select-String -Path $log -Pattern '^ui '
    if (!$summary -or $summary.Line -notmatch 'frames=20 intents=4 restored balanced$') { throw 'Incomplete UI probe' }
    $rows = Import-Csv "$root/$api/diff.csv" -Header frame,pixels,max,above,firstX,firstY
    $candidate = @($rows | Where-Object { $_.frame -like 'wpf-*' })
    if ($candidate.Count -ne 4) { throw "Missing WPF comparisons $api" }
    foreach ($row in $candidate) {
        $prior = @($rows | Where-Object { $_.frame -eq "old-$($row.frame)" })
        if ($prior.Count -ne 1 -or [int]$row.above -gt [int]$prior[0].above -or
            ($row.frame -eq 'wpf-1280-1' -and [int]$row.above -gt 0)) {
            throw "WPF regression $api $($row.frame)"
        }
        if ([int]$row.above -gt 0) { $failed++ }
        "$api $($row.frame) max=$($row.max) above=$($row.above)/$($row.pixels) previous=$($prior[0].above)" |
            Tee-Object "$root/summary.txt" -Append
    }
    $summary.Line | Tee-Object "$root/summary.txt" -Append
}

# Functional replay and WPF pixel acceptance are separate results. Keep
# the original one-unit tolerance for every pixel, including clipped edges.
if ($failed) {
    $message = "WPF pixel parity failed for $failed of 16 frames. See diff.csv in each output directory."
    if ($RequireWpfParity) { throw $message }
    Write-Warning $message
}

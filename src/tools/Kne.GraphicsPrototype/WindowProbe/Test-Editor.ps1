# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Run in a fresh PowerShell 7 process on Windows x64.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output, [string]$SdkBin = "$env:VULKAN_SDK/Bin")
$ErrorActionPreference = 'Stop'
if (Test-Path -LiteralPath $Output) { throw 'Choose a new directory' }
$root = (New-Item -ItemType Directory -Path $Output).FullName
& "$PSScriptRoot/Build-Probe.ps1" -Root $root -SdkBin $SdkBin -BaseOnly
$env:VK_LAYER_PATH = (Resolve-Path $SdkBin).Path
$env:VK_LAYER_VALIDATE_SYNC = '1'
$env:VK_LAYER_LOG_FILENAME = 'stdout'
$env:VK_LAYER_REPORT_FLAGS = 'warn,error,perf,info'
$probe = "$PSScriptRoot/bin/Release/net11.0/Kne.GraphicsPrototype.WindowProbe.dll"
foreach ($api in 'vk','gl') {
    $log = "$root/$api.log"
    dotnet $probe editor $api $root *> $log
    if ($LASTEXITCODE -or (Select-String -Path $log -Pattern 'Validation (Error|Warning|Performance)|VUID-|SYNC-HAZARD')) {
        Get-Content $log -Tail 14
        throw "Failed editor probe $api"
    }
    if ($api -eq 'vk' -and !(Select-String -Path $log -Pattern 'Synchronization')) { throw 'Missing validation' }
    $summary = Select-String -Path $log -Pattern '^editor (Vulkan|OpenGL) frames=16 balanced$'
    if (!$summary) { throw "Incomplete editor probe $api" }
    $summary.Line | Tee-Object "$root/summary.txt" -Append
}

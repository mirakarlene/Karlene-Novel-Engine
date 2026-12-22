# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output, [string]$SdkBin = "$env:VULKAN_SDK/Bin",
    [switch]$Reverse, [ValidateRange(1,5)][int]$Rounds = 5)
$ErrorActionPreference = 'Stop'
if (Test-Path -LiteralPath $Output) { throw 'Choose a new directory' }
if ($env:VK_INSTANCE_LAYERS -or $env:VK_LOADER_LAYERS_ENABLE) { throw 'Remove forced Vulkan layers for timing' }
$root = (New-Item -ItemType Directory -Path $Output).FullName
& "$PSScriptRoot/Build-Probe.ps1" -Root $root -SdkBin $SdkBin
$observer = (Resolve-Path "$PSScriptRoot/../../Kne.Baseline/bin/Release/net11.0-windows/Observe.exe").Path
# Keep the measured binaries unchanged across rounds even if the development
# tree is rebuilt during the series. Fixtures are read-only to each process.
Copy-Item "$PSScriptRoot/bin/Release/net11.0" "$root/host" -Recurse
$probe = "$root/host/Kne.GraphicsPrototype.WindowProbe.dll"
foreach ($round in 1..$Rounds) {
    $order = @('fp16','sdr','gl')
    if (($round % 2 -eq 0) -xor $Reverse.IsPresent) { [array]::Reverse($order) }
    foreach ($api in $order) {
        foreach ($mode in 'first','run') {
            $id = "$round-$api-$mode"
            $id | Add-Content "$root/order.txt"
            $params = if ($api -eq 'gl') { @('motion-gl',$mode) } else { @('motion-vk',$mode,$root) }
            $params += @("$root/$id",$observer,'--paired')
            if ($api -eq 'sdr') { $params += '--sdr' }
            dotnet $probe @params *> "$root/$id.log"
            if ($LASTEXITCODE) { throw "$id failed" }
            $log = Get-Content "$root/$id.log" -Raw
            $format = @{ fp16='R16G16B16A16Sfloat'; sdr='B8G8R8A8Unorm'; gl='RGBA8/' }[$api]
            if (!$log.Contains("Format = $format") -or !$log.Contains('hostReadbacks=0') -or !$log.Contains('Slots = 2')) {
                throw "$id format, capture or frame queue"
            }
        }
    }
}

# Export separate schemas because only the repeat includes steady motion.
$rows = & "$PSScriptRoot/Read-Outputs.ps1" -Source $root
foreach ($mode in 'first','run') {
    $rows | Where-Object mode -eq $mode | Export-Csv "$root/$mode.csv" -UseQuotes AsNeeded
}

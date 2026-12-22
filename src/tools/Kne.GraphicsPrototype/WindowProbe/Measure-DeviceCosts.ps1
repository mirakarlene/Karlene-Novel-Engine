# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output, [string]$SdkBin = "$env:VULKAN_SDK/Bin",
    [switch]$ClearOnly, [switch]$Reverse, [ValidateRange(1,5)][int]$Rounds = 5)
$ErrorActionPreference = 'Stop'
if (Test-Path -LiteralPath $Output) { throw 'Choose a new directory' }
if ($env:VK_INSTANCE_LAYERS -or $env:VK_LOADER_LAYERS_ENABLE) { throw 'Remove forced Vulkan layers for timing' }
$root = (New-Item -ItemType Directory -Path $Output).FullName
& "$PSScriptRoot/Build-Probe.ps1" -Root $root -SdkBin $SdkBin
$probe = "$PSScriptRoot/bin/Release/net11.0/Kne.GraphicsPrototype.WindowProbe.dll"
# Each invocation has a fresh process. Keep a second identical baseline in
# every round and change one variable at a time around the same base case.
$tests = @(
    foreach ($api in 'fp16','sdr','gl') {
        foreach ($variant in 'base','repeat','small','lazy','late-program','clear') { "$api-$variant" }
        if ($api -ne 'gl') { "$api-two" }
    }
    'sdr-colorspace'
    'gl-msaa'
    'sdr-direct'
    'sdr-target'
)
if ($ClearOnly) { $tests = @('sdr-clear','sdr-colorspace','fp16-clear') }
foreach ($round in 1..$Rounds) {
    $order = $tests.Clone()
    if (($round % 2 -eq 0) -xor $Reverse.IsPresent) { [array]::Reverse($order) }
    foreach ($test in $order) {
        $api,$variant = $test.Split('-',2)
        if ($variant -eq 'repeat') { $variant = 'base' }
        $id = "$round-$test"
        $id | Add-Content "$root/order.txt"
        dotnet $probe cost $api $variant $root "$root/$id" *> "$root/$id.log"
        if ($LASTEXITCODE) { throw "$id failed" }
        $result = Get-Content "$root/$id/cost.json" -Raw | ConvertFrom-Json
        $points = $result.samples.point
        if ($points[0] -ne 'host' -or $points[-1] -ne 'closed' -or
            ($api -ne 'gl' -and ($result.samples | Where-Object point -eq retired).owned -ne 0)) { throw "$id lifetime" }
        if ($variant -notin 'colorspace','clear','msaa','direct','target') {
            foreach ($point in 'skia','targets','texture-recorded','dialogue','effect','end') {
                if ($point -notin $points) { throw "$id missing $point" }
            }
        }
    }
}

& "$PSScriptRoot/Read-DeviceCosts.ps1" -Source $root | Export-Csv "$root/costs.csv" -UseQuotes AsNeeded

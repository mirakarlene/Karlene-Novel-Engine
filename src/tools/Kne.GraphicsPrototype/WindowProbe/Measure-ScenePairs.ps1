# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Recompute either a live Test-OpenGL output or an archived series.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Source, [switch]$Reverse)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path $Source).Path
$plan = @(Import-Csv "$root/plan.csv")
$runs = @(Import-Csv "$root/summary.csv")
if ($plan.Count -ne 30 -or $runs.Count -ne 30) { throw 'Expected five complete rounds' }
$archive = Test-Path "$root/times.csv"
if ($archive) {
    $rows = @(Import-Csv "$root/times.csv")
    if ($rows.Count -ne 9000) { throw 'Expected 9000 samples' }
}
function Get-Median([double[]]$Values) {
    return @($Values | Sort-Object)[[int][math]::Floor($Values.Length / 2)]
}

# Preserve the order of the two AA launches. For AB and BA always
# subtract Vulkan from GL regardless of which process ran first.
$index = 0
$pairs = foreach ($round in 1..5) {
    $apis = if (($round % 2 -eq 1) -xor $Reverse.IsPresent) { 'vk','gl' } else { 'gl','vk' }
    foreach ($kind in 'control','first','repeat') {
        $order = if ($kind -eq 'control') { 'vk','vk' } else { $apis }
        $pair = @()
        foreach ($position in 0,1) {
            $api = $order[$position]
            $name = "$round-$kind-$position-$api"
            $entry = $plan[$index]
            $record = $runs[$index]
            # Export-Csv on Russian Windows can emit quoted decimal commas.
            # Keep raw rows untouched and parse the per-process summary explicitly.
            foreach ($key in 'p50','p95','p99','max','submit95','present95') {
                $record.$key = [double]::Parse($record.$key.Replace(',', '.'), [cultureinfo]::InvariantCulture)
            }
            if ($record.run -cne $name -or $entry.round -ne $round -or $entry.kind -ne $kind -or
                $entry.position -ne $position -or $entry.api -ne $api) { throw "Out of order $name" }
            if ($archive) {
                $block = $rows[($index*300)..($index*300+299)]
                if (@($block | Where-Object run -ne $name).Count) { throw "Unexpected samples for $name" }
            } else {
                $block = @(Import-Csv "$root/$name/present-ms.csv")
            }
            if ($block.Count -ne 300) { throw "$name sample count" }
            $total = @($block | ForEach-Object { [double]$_.total } | Sort-Object)
            $submit = @($block | ForEach-Object { [double]$_.recordSubmit } | Sort-Object)
            $present = @($block | ForEach-Object { [double]$_.present } | Sort-Object)
            if ($total[0] -le 0 -or ![double]::IsFinite($total[-1]) -or
                $total[149] -ne $record.p50 -or $total[284] -ne $record.p95 -or
                $total[296] -ne $record.p99 -or $total[-1] -ne $record.max -or
                $submit[284] -ne $record.submit95 -or $present[284] -ne $record.present95 -or
                @($total | Where-Object { $_ -gt 16.67 }).Count -ne $record.over16 -or
                @($total | Where-Object { $_ -gt 33.33 }).Count -ne $record.over33) { throw "Wrong metrics $name" }
            $pair += $record
            $index++
        }
        if ($order[0] -eq 'gl') { [array]::Reverse($pair) }
        [pscustomobject]@{ round=$round; kind=$kind; left=$pair[0]; right=$pair[1]
            delta=[math]::Round(([double]$pair[1].p95 - [double]$pair[0].p95),4) }
    }
}

foreach ($kind in 'control','first','repeat') {
    $set = @($pairs | Where-Object kind -eq $kind)
    $d = $set.delta
    "$kind p95 deltas $($d -join ', ') median=$(Get-Median $d) min=$(($d | Measure-Object -Minimum).Minimum) max=$(($d | Measure-Object -Maximum).Maximum) negative=$(@($d | Where-Object { $_ -lt 0 }).Count) positive=$(@($d | Where-Object { $_ -gt 0 }).Count)"
    foreach ($side in 'left','right') {
        $items = $set.$side
        $metrics = foreach ($key in 'p50','p95','p99','submit95','present95') { "$key=$(Get-Median $items.$key)" }
        "$side $($metrics -join ' ') max=$(($items.max | Measure-Object -Maximum).Maximum) over16=$(($items.over16 | Measure-Object -Sum).Sum)/1500 over33=$(($items.over33 | Measure-Object -Sum).Sum)/1500"
    }
}

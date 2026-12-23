# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Aggregate within each order separately. Preserve all five signed pair
# differences and AA spreads in the native units of the chosen metric.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Source)
$ErrorActionPreference='Stop'
[Threading.Thread]::CurrentThread.CurrentCulture=[Globalization.CultureInfo]::InvariantCulture
$inputRows=@{}
$apis='wpf','vk','gl','reserve'
$protocols = [Collections.Generic.HashSet[string]]::new()
foreach ($series in 'aa','forward','reverse') {
    # Old reports predate the optional WGC interval and used the default.
    $path = "$Source/$series/capture.txt"
    $protocol = if (Test-Path $path) { (Get-Content $path -Raw).Trim() } else { 'default' }
    [void]$protocols.Add($protocol)
    if ($protocols.Count -gt 1) { throw 'Mixed WGC capture intervals' }
    $rows=Import-Csv "$Source/$series/runs.csv"
    $order=foreach ($round in 1..5) {
        $current=$apis.Clone()
        if ($series -ne 'aa' -and (($round % 2 -eq 0) -xor ($series -eq 'reverse'))) { [array]::Reverse($current) }
        foreach ($api in $current) { "$round-$api" }
    }
    if (($rows.id -join '|') -ne ($order -join '|')) { throw "Incomplete or reordered $series" }
    foreach ($row in $rows) { $inputRows["$series-$($row.id)"]=$row }
}
function Get-Series($series,$api,$key) {
    $values=foreach ($round in 1..5) {
        $value=$inputRows["$series-$round-$api"].$key
        if (![string]::IsNullOrWhiteSpace($value)) { [double]$value }
    }
    if ($values.Count -eq 5) { $values }
}
function Get-Median($v) { ($v | Sort-Object)[2] }
function Get-Spread($v) { $s=$v | Sort-Object; $s[4]-$s[0] }
$stats=foreach ($key in $rows[0].PSObject.Properties.Name) {
    if ($key -eq 'id') { continue }
    foreach ($api in $apis) {
        foreach ($series in 'aa','forward','reverse') {
            $v=Get-Series $series $api $key
            if ($v) {
                $sorted=$v | Sort-Object
                [pscustomobject]@{series=$series;api=$api;metric=$key;min=$sorted[0];median=$sorted[2];max=$sorted[4];span=($sorted[4]-$sorted[0])}
            }
        }
    }
}
$stats | Export-Csv "$Source/statistics.csv"
$pairs=foreach ($key in 'visibleMs','publishMs','changedHz','p95','p99','send95','send99','gpu95','record95',
    'wsMiB','privateMiB','dedicatedMiB','sharedMiB','transitionMiB','readyMs','replyMs','cpuMs','allocMiB') {
    foreach ($pair in 'wpf-vk','wpf-gl','vk-gl','gl-reserve') {
        $left,$right=$pair.Split('-')
        $a=Get-Series aa $left $key
        $b=Get-Series aa $right $key
        if (!$a -or !$b) { continue }
        foreach ($series in 'forward','reverse') {
            $u=Get-Series $series $left $key
            $v=Get-Series $series $right $key
            if (!$u -or !$v) { continue }
            $differences=foreach ($i in 0..4) { $v[$i]-$u[$i] }
            [pscustomobject]@{series=$series;pair=$pair;metric=$key;left=Get-Median $u;right=Get-Median $v
                leftAA=Get-Spread $a;rightAA=Get-Spread $b;delta=Get-Median $differences
                higher=@($differences | Where-Object { $_ -gt 0 }).Count
                lower=@($differences | Where-Object { $_ -lt 0 }).Count
                differences=$differences -join ' '}
        }
    }
}
$pairs | Export-Csv "$Source/pairs.csv"

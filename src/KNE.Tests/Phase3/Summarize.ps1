# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

[CmdletBinding()]
param([Parameter(Mandatory)] [string] $InputFile, [switch] $History)
$ErrorActionPreference = 'Stop'
$culture = [Globalization.CultureInfo]::InvariantCulture

function Get-SessionQuantile($Rows, $Column, $Fraction) {
    $values = @($Rows | ForEach-Object {
        if ($_.$Column -ne '') { [double]::Parse($_.$Column, $culture) }
    } | Sort-Object)
    if (!$values.Count) { return $null }
    if ($Fraction -eq 0.5 -and $values.Count % 2 -eq 0) {
        return ($values[$values.Count / 2 - 1] + $values[$values.Count / 2]) / 2
    }
    return $values[[Math]::Ceiling($values.Count * $Fraction) - 1]
}

$data = Import-Csv -LiteralPath $InputFile -Delimiter "`t"
if ($History) {
    if ($data.Count -ne 3980) { throw 'Incomplete history sample' }
    "command`tlines`tn`tmedian_ms`tp95_ms`tlogic_ms`treply_bytes"
    foreach ($command in 'advance','capture') {
        foreach ($start in 2,91,181) {
            $end = $start + 19
            $rows = @($data | Where-Object { $_.command -eq $command -and [int]$_.line -ge $start -and [int]$_.line -le $end })
            if ($rows.Count -ne 200) { throw "$command $start" }
            $line = @($command, "$start-$end", $rows.Count, (Get-SessionQuantile $rows client_ms 0.5),
                (Get-SessionQuantile $rows client_ms 0.95), (Get-SessionQuantile $rows logic_ms 0.5),
                (Get-SessionQuantile $rows received 0.5))
            ($line | ForEach-Object { if ($_ -is [double]) { $_.ToString('0.######', $culture) } else { $_ } }) -join "`t"
        }
    }
    return
}
$commands = 'restore','tick1','tick2','capture','input','checkpoint','write','read','advance','resume','rollback'
if ($data.Count -ne 300 * $commands.Count) { throw 'Incomplete session sample' }
"command`tn`tmedian_ms`tp95_ms`tmax_pair_delta_ms`tlogic_ms`trequest_bytes`treply_bytes`tworker_ws_bytes`tworker_private_bytes`tclient_alloc_bytes"
foreach ($command in $commands) {
    $rows = @($data | Where-Object command -eq $command)
    # Independent workers make the arm median the unit of comparison.
    $diff = foreach ($pair in 1..5) {
        $medians = foreach ($arm in 'A','B') {
            $sample = @($rows | Where-Object { $_.pair -eq $pair -and $_.arm -eq $arm })
            if ($sample.Count -ne 30 -or ($sample.run -join ',') -ne (0..29 -join ',')) { throw "$command $pair $arm" }
            Get-SessionQuantile $sample client_ms 0.5
        }
        [Math]::Abs($medians[0] - $medians[1])
    }
    $line = @($command, $rows.Count, (Get-SessionQuantile $rows client_ms 0.5),
        (Get-SessionQuantile $rows client_ms 0.95), ($diff | Measure-Object -Maximum).Maximum)
    foreach ($column in 'logic_ms','sent','received','worker_ws','worker_private','allocated') {
        $line += (Get-SessionQuantile $rows $column 0.5)
    }
    ($line | ForEach-Object { if ($_ -is [double]) { $_.ToString('0.######', $culture) } else { $_ } }) -join "`t"
}

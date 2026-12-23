# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Reduce complete Test-Budget -Series control runs only. Never equate
# observer callbacks with new positions or physical scan-out times.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Source, [Parameter(Mandatory)][string]$Output)
$ErrorActionPreference = 'Stop'
[Threading.Thread]::CurrentThread.CurrentCulture = [Globalization.CultureInfo]::InvariantCulture
if (Test-Path -LiteralPath $Output) { throw 'Choose a new report' }
function Get-Intervals($points) {
    for ($i=1; $i -lt $points.Count; $i++) {
        $dt = [long]$points[$i].at100ns - [long]$points[$i-1].at100ns
        if ($dt -lt 0) { throw 'Reversed timestamps' }
        $dt / 10000
    }
}
function Get-P95($times) { $times[[Math]::Ceiling(.95 * $times.Count)-1] }
$rows = foreach ($run in Get-Content "$Source/order.txt") {
    $round,$api = $run.Split(' ')
    $folder = "$Source/$round/$api"
    $points = Import-Csv "$folder/positions.csv"
    # x=20 is the pre-roll marker. Only the motion range counts.
    $issued = @($points | Where-Object { $_.kind -eq 'predicted' -and [int]$_.x -ge 32 })
    $seen = @($points | Where-Object { $_.kind -eq 'observed' -and [int]$_.x -ge 32 })
    $unique = @($seen | Group-Object x | ForEach-Object { $_.Group[0] } | Sort-Object { [long]$_.at100ns })
    if ($unique.Count -lt 2 -or $unique[-1].x -ne $issued[-1].x) { throw "Incomplete run $run" }
    $starts = @(Get-Intervals $issued | Sort-Object)
    $changes = @(Get-Intervals $unique | Sort-Object)
    [pscustomobject]@{
        round=$round; api=$api; everyUpdate=(Test-Path "$folder/interval.txt")
        issued=$issued.Count; samples=$seen.Count; positions=$unique.Count
        skipped=600-$issued.Count; unobserved=$issued.Count-$unique.Count
        start95=Get-P95 $starts; startMax=$starts[-1]
        change95=Get-P95 $changes; changeMax=$changes[-1]
    }
}
if (!$rows -or @($rows.everyUpdate | Sort-Object -Unique).Count -ne 1) { throw 'Empty or mixed capture protocol' }
$rows | Export-Csv -Path $Output

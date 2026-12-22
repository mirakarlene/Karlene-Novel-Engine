# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Keep all launches including incomplete sampling intervals. Remove absolute
# paths and QPC origins so that two reports can be compared on another host.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Source, [Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference = 'Stop'
[Threading.Thread]::CurrentThread.CurrentCulture = [cultureinfo]::InvariantCulture
$target = (New-Item -ItemType Directory -Path $Destination).FullName
$rows = @(& "$PSScriptRoot/Read-Outputs.ps1" -Source $Source)
foreach ($mode in 'first','run') {
    $rows | Where-Object mode -eq $mode | Export-Csv "$target/$mode.csv" -UseQuotes AsNeeded
}
$intervals = foreach ($row in $rows) {
    $id = "$($row.round)-$($row.api)-$($row.mode)"
    $dir = "$Source/$id"
    $e = Get-Content "$dir/events.json" -Raw | ConvertFrom-Json
    $ticks = @(Import-Csv "$dir/ticks.csv")
    $display = @(Import-Csv "$dir/display.csv")
    $prev = $null
    $changes = @(foreach ($s in $display) {
        if ($null -ne $prev -and $prev -ne $s.hash) { [long]$s.time100ns }
        $prev = $s.hash
    })
    $times = [ordered]@{
        submitted = [long[]]$ticks.submitted100ns
        sample = [long[]]$display.time100ns
        change = $changes
    }
    foreach ($series in $times.Keys) {
        $offsets = foreach ($at in $times[$series]) { $at - $e.trigger }
        [pscustomobject]@{
            id=$id;series=$series;published=$e.published-$e.trigger;start=$e.start-$e.trigger
            end=$e.end-$e.trigger;offsets100ns=$offsets -join ' '
        }
    }
}
$intervals | Export-Csv "$target/intervals.csv" -UseQuotes AsNeeded

# Subtract within a round before aggregating. Separate the two orders.
$deltas = foreach ($r in $rows | Group-Object round,mode) {
    $a = $r.Group | Where-Object api -eq fp16
    if ($r.Count -ne 3 -or !$a) { throw "Incomplete round $($r.Name)" }
    foreach ($b in $r.Group | Where-Object api -ne fp16) {
        $pair = [ordered]@{round=$a.round;mode=$a.mode;difference="$($b.api)-fp16"}
        foreach ($key in 'deviceMs','setupMs','visibleMs','effect-ws','effect-priv','effect-dedicated','effect-shared','gpu95','visible95','submission95') {
            $pair[$key] = if ($null -ne $a.$key -and $null -ne $b.$key) { [math]::Round($b.$key - $a.$key,4) }
        }
        [pscustomobject]$pair
    }
}
$deltas | Export-Csv "$target/pairs.csv" -UseQuotes AsNeeded

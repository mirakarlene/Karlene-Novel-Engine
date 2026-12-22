# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

[CmdletBinding()]
param([Parameter(Mandatory)][string]$Source)
$ErrorActionPreference = 'Stop'
[Threading.Thread]::CurrentThread.CurrentCulture = [cultureinfo]::InvariantCulture

function Get-Rank($values, [double]$p) {
    $sorted = @($values | Sort-Object)
    if ($sorted.Count -lt 1) { throw 'Empty interval' }
    [math]::Round($sorted[[math]::Ceiling($sorted.Count*$p)-1],4)
}

function Get-MiB($bytes) {
    if ($null -ne $bytes) { [math]::Round($bytes/1MB,3) }
}

$hashes = @{}
foreach ($id in Get-Content "$Source/order.txt") {
    $round,$api,$mode = $id.Split('-')
    $log = Get-Content "$Source/$id.log" -Raw
    if ($log -notmatch 'deviceUs=(\d+) setupUs=(\d+)' -or !$log.Contains('hostReadbacks=0')) { throw "Incomplete $id" }
    $device = [double]$Matches[1]/1000
    $setup = [double]$Matches[2]/1000
    $dir = "$Source/$id"
    foreach ($file in 'input.json','glyphs.json') {
        $hash = (Get-FileHash "$dir/$file").Hash
        if ($hashes["$mode/$file"] -and $hashes["$mode/$file"] -ne $hash) { throw "$id unequal $file" }
        $hashes["$mode/$file"] = $hash
    }
    $events = Get-Content "$dir/events.json" -Raw | ConvertFrom-Json
    $ticks = @(Import-Csv "$dir/ticks.csv")
    $display = @(Import-Csv "$dir/display.csv")
    $prev = $null
    $changes = @(foreach ($sample in $display) {
        if ($null -ne $prev -and $prev -ne $sample.hash) { [long]$sample.time100ns }
        $prev = $sample.hash
    })
    $visible = $changes | Where-Object { $_ -gt $events.published -and $_ -lt $events.end } | Select-Object -First 1
    if (!$visible -or [long]$display[0].time100ns -ge $events.trigger) { throw "$id missing reference or response" }
    $stats = [ordered]@{
        round=$round;api=$api;mode=$mode;deviceMs=$device;setupMs=$setup
        submitMs=($events.published-$events.trigger)/10000;visibleMs=($visible-$events.trigger)/10000
    }
    foreach ($point in 'dialogue','effect','end') {
        $m = $events.memory | Where-Object point -eq $point
        foreach ($kind in 'ws','priv','dedicated','shared') { $stats["$point-$kind"] = Get-MiB $m.$kind }
    }
    $closed = Get-Content "$dir/closed.json" -Raw | ConvertFrom-Json
    $stats.closedPrivate = Get-MiB $closed.priv
    $stats.closedVideo = Get-MiB $closed.dedicated
    $stats.missed = $events.Missed
    $stats.dialogueMs = ([long]$ticks[0].end100ns-[long]$ticks[0].start100ns)/10000
    if ($mode -eq 'run') {
        $motion = @($ticks | Where-Object phase -eq motion)
        $stats.draws = $motion.Count
        $stats.samples = @($display | Where-Object { [long]$_.time100ns -ge $events.start -and [long]$_.time100ns -lt $events.end }).Count
        $times = @($changes | Where-Object { $_ -ge $events.start -and $_ -lt $events.end })
        $stats.changes = $times.Count
        $stats.repeated = $stats.samples - $stats.changes
        $stats.gpu95 = Get-Rank ([double[]]$motion.gpu) .95
        foreach ($series in 'visible','submission') {
            if ($series -eq 'submission') { $times = [long[]]$motion.submitted100ns }
            $dt = @(for ($i=1;$i -lt $times.Count;$i++) { ($times[$i]-$times[$i-1])/10000 })
            foreach ($p in 50,95,99,100) { $stats["$series$p"] = Get-Rank $dt ($p/100) }
            foreach ($limit in 16.67,33.33) {
                $stats["$series-over$limit"] = [math]::Round(100*@($dt | Where-Object { $_ -gt $limit }).Count/$dt.Count,2)
            }
        }
    }
    [pscustomobject]$stats
}

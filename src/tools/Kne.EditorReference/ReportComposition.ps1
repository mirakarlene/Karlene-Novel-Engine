# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.0
param([Parameter(Mandatory)][string]$Root)

$ErrorActionPreference = 'Stop'
$meta = Import-Csv "$Root/window.csv"
$hz = [long]$meta.frequency
$limit = 5*$hz
$ms = 1000.0/$hz
function Find-Next([long[]]$List,[long]$At) {
    $index = [Array]::BinarySearch($List,$At)
    if ($index -lt 0) { $index = -bnot $index }
    if ($index -ge $List.Length) { return [long]::MaxValue }
    return $List[$index]
}
function Measure-Series([string]$Name,[double[]]$Values) {
    if (!$Values.Count) { throw "No samples for $Name" }
    [Array]::Sort($Values)
    $metrics[$Name+'50'] = $Values[[math]::Ceiling($Values.Length * .50)-1].ToString('F3',[cultureinfo]::InvariantCulture)
    $metrics[$Name+'95'] = $Values[[math]::Ceiling($Values.Length * .95)-1].ToString('F3',[cultureinfo]::InvariantCulture)
}

foreach ($route in 'WPF','Vulkan','OpenGL') {
    $ticks = Import-Csv "$Root/$route-ticks.csv"
    $etw = Import-Csv "$Root/$route-etw.csv"
    $display = Import-Csv "$Root/$route-display.csv"
    if (!$display) { throw "No motion on $route" }
    $events = @{}
    foreach ($group in ($etw | Group-Object id)) {
        $events[[int]$group.Name] = [long[]]$group.Group.tick
    }
    foreach ($id in 11027,11028,11032,11033,11034,11035,11060) {
        if (!$events.ContainsKey($id)) { throw "$route missing ETW $id" }
        [Array]::Sort($events[$id])
    }
    $byTime = @{}
    foreach ($p in $display) {
        $at = [long]$p.tick
        if ($byTime.ContainsKey($at) -or $p.dropped -notin '0','1') { throw 'Ambiguous present' }
        $byTime[$at] = $p
    }
    [long[]]$pm = $display.tick
    [Array]::Sort($pm)
    $seen = [Collections.Generic.HashSet[long]]::new()
    $changes = @($ticks | Where-Object { $_.submit -ne '' -and [long]$_.tick -ge 0 -and [long]$_.tick -lt $limit })
    $presents = @($display | Where-Object { [long]$_.tick -ge 0 -and [long]$_.tick -lt $limit })
    $shown = @($presents | Where-Object dropped -eq '0')
    if (!$changes.Count -or $shown.Count -lt 2) { throw "No motion on $route" }

    # WPF emits no shared frame ID. Require one ordered chain per candidate
    # and keep unmatched submissions in the denominator. A present that
    # started during the callback may still belong to the previous update.
    $links = for ($i=0; $i -lt $changes.Count; $i++) {
        $t = $changes[$i]
        $sent = [long]$t.submit
        $returned = [long]$t.returned
        if ($returned -lt $sent -or $sent -lt [long]$t.tick) { throw 'Clock order' }
        $commit = Find-Next $events[11060] $returned
        if ($commit -eq [long]::MaxValue -or ($i+1 -lt $changes.Count -and $commit -ge [long]$changes[$i+1].submit)) { continue }
        $queue = Find-Next $events[11027] $commit
        if ($queue -eq [long]::MaxValue -or $queue -ge (Find-Next $events[11060] ($commit+1))) { continue }
        $queued = Find-Next $events[11028] $queue
        $render = Find-Next $events[11032] $queued
        $rendered = Find-Next $events[11033] $render
        $present = Find-Next $events[11034] $rendered
        $end = Find-Next $events[11035] $present
        if ($end -ge (Find-Next $events[11027] ($queue+1))) { continue }
        $call = Find-Next $pm $present
        if ($call -gt $end -or (Find-Next $pm ($call+1)) -le $end) { continue }
        $p = $byTime[$call]
        if ($p.dropped -eq '1' -or !$seen.Add($call)) { continue }
        [pscustomobject]@{
            frame=[int]$t.frame; commit=($commit-$returned)*$ms; queue=($queue-$commit)*$ms
            process=($queued-$queue)*$ms; render=($rendered-$render)*$ms
            waitApi=($call-$present)*$ms
            prep=($call-$queue)*$ms; untilPresent=($call-$sent)*$ms
            total=($call-$sent)*$ms+[double]$p.displayMs
        }
    }
    $links = @($links)
    $metrics = [ordered]@{
        width=$meta.width; route=$route; changed=$changes.Count; presents=$presents.Count
        displayed=$shown.Count; dropped=$presents.Count-$shown.Count; matched=$links.Count
        gen0=[int]$changes[-1].gen0-[int]$changes[0].gen0
    }
    if (Test-Path "$Root/$route-plain.csv") {
        $control = Import-Csv "$Root/$route-plain.csv"
        $metrics.plainChanges = $control.Count
        $plainSteps = for ($i=1; $i -lt $control.Count; $i++) {
            ([long]$control[$i].tick - [long]$control[$i-1].tick)*$ms
        }
        Measure-Series plainStep $plainSteps
    }
    $steps = for ($i=1; $i -lt $changes.Count; $i++) {
        if ([int]$changes[$i].frame -le [int]$changes[$i-1].frame) { throw 'Duplicate or reversed motion' }
        ([long]$changes[$i].tick - [long]$changes[$i-1].tick)*$ms
    }
    Measure-Series step $steps
    Measure-Series submit ($changes | ForEach-Object { ([long]$_.returned-[long]$_.submit)*$ms })
    Measure-Series api $shown.apiMs
    Measure-Series ready $shown.readyMs
    Measure-Series display $shown.displayMs
    Measure-Series tail ($shown | ForEach-Object { [double]$_.displayMs-[double]$_.readyMs })
    $times = @($shown | ForEach-Object { [long]$_.tick*$ms+[double]$_.displayMs } | Sort-Object)
    $gaps = for ($i=1; $i -lt $times.Count; $i++) { $times[$i]-$times[$i-1] }
    Measure-Series interval $gaps
    foreach ($field in 'commit','queue','process','render','waitApi','prep','untilPresent','total') { Measure-Series $field $links.$field }
    [pscustomobject]$metrics
}

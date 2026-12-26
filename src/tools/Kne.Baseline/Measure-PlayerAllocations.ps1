# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Source, [Parameter(Mandatory)][string]$Output,
    [switch]$Archive)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
[Threading.Thread]::CurrentThread.CurrentCulture = [cultureinfo]::InvariantCulture
$dest = (New-Item $Output -ItemType Directory).FullName
if ($Archive) { $raw = (New-Item "$dest/raw" -ItemType Directory).FullName }
$times = [Collections.Generic.List[object]]::new()
$pauses = [Collections.Generic.List[object]]::new()

function Add-Distribution([string]$metric, [double[]]$values) {
    $n = $values.Count
    if (!$n) { throw "No samples for $metric" }
    [Array]::Sort($values)
    $times.Add([pscustomobject]@{
        run=$name; metric=$metric; n=$n
        p50=$values[[math]::Ceiling(.50*$n)-1]; p95=$values[[math]::Ceiling(.95*$n)-1]
        p99=$values[[math]::Ceiling(.99*$n)-1]; max=$values[-1]
        over20ms=$(if ($metric -ne 'staBytes') { @($values.Where({$_ -gt 20})).Count })
    })
}

$runs = foreach ($name in 'before','after','repeat','return','motion','verboseBefore','verboseAfter') {
    $dir = "$Source/$name"
    $r = Import-Csv "$dir/range.csv"
    $lo = [long]$r.begin
    $hi = [long]$r.end
    $hz = [long]$r.frequency
    if ($hz -le 0 -or $hi-$lo -ne 90*$hz) { throw "Expected a 90 second trace for $name" }
    $pm = @(Import-Csv "$dir/present.csv")
    if (!$pm.Count -or [long]$pm[0].QPCTime -gt $lo -or [long]$pm[-1].QPCTime -lt $hi) {
        throw "Incomplete ETW trace in $name"
    }
    $last = 0L
    foreach ($p in $pm) {
        if ($p.ProcessID -ne $r.process -or $p.SwapChainAddress -ne $pm[0].SwapChainAddress -or
            [long]$p.QPCTime -le $last -or $p.Dropped -notin '0','1') { throw "Unexpected PresentMon stream in $name" }
        $last = [long]$p.QPCTime
    }
    $events = @($pm.Where({[long]$_.QPCTime -ge $lo -and [long]$_.QPCTime -lt $hi}))
    $shown = @($events.Where({$_.Dropped -eq '0' -and [double]$_.msUntilDisplayed -gt 0}))
    Add-Distribution present $events.msBetweenPresents
    Add-Distribution display $shown.msBetweenDisplayChange

    # A wake precedes paint. Only use complete consecutive STA intervals
    # inside the window. An ETW event near either edge can fall outside.
    $all = @(Import-Csv "$dir/wake.csv")
    $scale = $hz/1e7
    if (!$all.Count -or [long]$all[0].sta*$scale -gt $lo -or [long]$all[-1].sta*$scale -lt $hi) {
        throw "Incomplete allocation trace in $name"
    }
    $wake = @($all.Where({[long]$_.sta*$scale -ge $lo -and [long]$_.sta*$scale -lt $hi}))
    $n = $wake.Count-1
    if ($n -lt 2) { throw "Missing wake samples in $name" }
    # Map each slow submission to the overlapping STA intervals. A
    # positive delta only brackets a pause, it does not locate its start.
    $slow = @($events.Where({[double]$_.msBetweenPresents -gt 20}))
    $near = [Collections.Generic.HashSet[long]]::new()
    $bytes = for ($i=1; $i -le $n; ++$i) {
        $a = $wake[$i-1]
        $b = $wake[$i]
        $delta = [long]$b.staBytes-[long]$a.staBytes
        $pause = [long]$b.pause-[long]$a.pause
        if ($delta -lt 0 -or $pause -lt 0 -or [long]$b.sta -le [long]$a.sta) { throw "Invalid counters in $name" }
        if ($pause -gt 0) {
            foreach ($event in $slow) {
                $tick = [long]$event.QPCTime
                if ($tick -ge [long]$a.sta*$scale -and
                    $tick-[double]$event.msBetweenPresents*$hz/1000 -le [long]$b.sta*$scale) {
                    [void]$near.Add($tick)
                }
            }
            $pauses.Add([pscustomobject]@{
                run=$name; startMs=[math]::Round(([long]$a.sta*$scale-$lo)*1000/$hz,4)
                endMs=[math]::Round(([long]$b.sta*$scale-$lo)*1000/$hz,4); pauseMs=$pause/10000
            })
        }
        $delta
    }
    Add-Distribution staBytes $bytes
    $first = $wake[0]
    $end = $wake[-1]
    $capture = @()
    $changed = 0
    if ($name -eq 'motion') {
        $capture = @(Import-Csv "$dir/display.csv" | Where-Object {
            $tick = [long]$_.time100ns*$scale
            $tick -ge $lo -and $tick -lt $hi
        })
        for ($i=1; $i -lt $capture.Count; ++$i) {
            if ($capture[$i].hash -ne $capture[$i-1].hash) { ++$changed }
        }
        if (!$changed) { throw 'No animated dialogue samples' }
    } elseif (Test-Path "$dir/display.csv") { throw "Unexpected capture observer in $name" }
    if ($Archive) {
        # The local PID and the address of the swapchain are not portable.
        $out = (New-Item "$raw/$name" -ItemType Directory).FullName
        $r.process = '1'
        $r | Export-Csv "$out/range.csv" -NoTypeInformation
        Copy-Item "$dir/wake.csv" $out
        if ($capture.Count) { $capture | Select-Object time100ns,hash | Export-Csv "$out/display.csv" -NoTypeInformation }
        foreach ($e in $pm) { $e.ProcessID = '1'; $e.SwapChainAddress = '1' }
        $pm | Select-Object ProcessID,SwapChainAddress,QPCTime,PresentMode,SyncInterval,AllowsTearing,Dropped,
            msBetweenDisplayChange,msBetweenPresents,msUntilDisplayed | Export-Csv "$out/present.csv" -NoTypeInformation
    }
    [pscustomobject]@{
        run=$name; width=$r.width; height=$r.height; intervals=$n
        staBytes=[math]::Round(([long]$end.staBytes-[long]$first.staBytes)/$n,2)
        processBytes=[math]::Round(([long]$end.processBytes-[long]$first.processBytes)/$n,2)
        gen0=[int]$end.gen0-[int]$first.gen0; gen1=[int]$end.gen1-[int]$first.gen1; gen2=[int]$end.gen2-[int]$first.gen2
        pauseMs=([long]$end.pause-[long]$first.pause)/10000
        slowPresents=$slow.Count; nearPause=$near.Count
        presented=$events.Count; shown=$shown.Count; dropped=@($events.Where({$_.Dropped -eq '1'})).Count
        captures=$capture.Count; changes=$changed
        modes=($events | Group-Object PresentMode,SyncInterval,AllowsTearing | ForEach-Object { "$($_.Name) ($($_.Count))" }) -join ' / '
    }
}
$runs | Export-Csv "$dest/runs.csv" -NoTypeInformation
$times | Export-Csv "$dest/timings.csv" -NoTypeInformation
$pauses | Export-Csv "$dest/pauses.csv" -NoTypeInformation
if ($Archive) {
    Compress-Archive "$raw/*" "$dest/raw.zip"
    (Get-FileHash "$dest/raw.zip").Hash | Set-Content "$dest/raw.sha256" -Encoding ASCII
}

# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Source, [Parameter(Mandatory)][string]$Output, [switch]$Archive,
    [switch]$PhaseOnly)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
[Threading.Thread]::CurrentThread.CurrentCulture = [cultureinfo]::InvariantCulture
$dest = (New-Item $Output -ItemType Directory).FullName
if ($Archive) { $raw = (New-Item "$dest/raw" -ItemType Directory).FullName }
$times = [Collections.Generic.List[object]]::new()
$tails = [Collections.Generic.List[object]]::new()

function Test-CurrentSample($sample) {
    # Mirror DisplayCadence.IsCurrent in 100 ns units. DWM's nominal
    # period may stay constant while its last blank stops advancing.
    $age = [long]$sample.now-[long]$sample.blank
    $period = [long]$sample.period
    return ($period -ge 10000 -and $period -le 500000 -and [long]$sample.blank -gt 0 -and
        $age -ge -$period -and $age -le 5000000)
}

function Add-Distribution([string]$metric, [double[]]$values) {
    $n = $values.Count
    if (!$n) { throw "Missing $metric in $name" }
    [Array]::Sort($values)
    $times.Add([pscustomobject]@{
        run=$name; metric=$metric; n=$n
        p50=$values[[math]::Ceiling(.5*$n)-1]; p95=$values[[math]::Ceiling(.95*$n)-1]
        p99=$values[[math]::Ceiling(.99*$n)-1]; max=$values[-1]
    })
}

$names = foreach ($block in '60a','30a','144a','60b') {
    foreach ($mode in 'FIFO','MAILBOX') {
        foreach ($clock in 'dwm','own') { "$block-$mode-$clock" }
    }
}
if ($PhaseOnly) { $names = '60a-FIFO-dwm','60a-FIFO-own' }
$runs = foreach ($name in $names) {
    $dir = "$Source/$name"
    $r = Import-Csv "$dir/range.csv"
    $c = Import-Csv "$dir/cadence.csv"
    $fps = [int]$c.fps
    $lo = [long]$r.begin
    $hi = [long]$r.end
    $ms = [double]$r.frequency/1000
    $seconds = ($hi-$lo)/($ms*1000)
    $block,$mode,$clock = $name.Split('-')
    if ($ms -le 0 -or $seconds -ne $(if ($fps -eq 60) {16} else {10}) -or
        $block.TrimEnd([char[]]'ab') -ne $fps -or $mode -ne $c.mode -or $clock -ne $c.clock -or [int]$c.images -le 0) {
        throw "Unexpected run parameters in $name"
    }
    $frames = @(Import-Csv "$dir/frames.csv")
    $wake = @(Import-Csv "$dir/wake.csv")
    $pm = @(Import-Csv "$dir/present.csv")
    $action = Import-Csv "$dir/action.csv"
    $first = @($frames.Where({$_.publication -eq '2'}, 'First', 1))
    if (!$first.Count -or [long]$first[0].enter -lt [long]$action.invoked) { throw "Missing response in $name" }
    if (!$pm.Count -or [long]$pm[0].QPCTime -gt $lo -or [long]$pm[-1].QPCTime -lt $hi -or
        [long]$frames[0].enter -gt $lo -or [long]$frames[-1].enter -lt $hi -or
        [long]$wake[0].sta*$ms/10000 -gt $lo -or [long]$wake[-1].sta*$ms/10000 -lt $hi) {
        throw "Incomplete recording in $name"
    }
    $last = 0L
    foreach ($p in $pm) {
        if ($p.ProcessID -ne $r.process -or $p.SwapChainAddress -ne $pm[0].SwapChainAddress -or
            [long]$p.QPCTime -le $last -or $p.Dropped -notin '0','1') { throw "Unexpected stream in $name" }
        $last = [long]$p.QPCTime
    }
    $events = @($pm.Where({[long]$_.QPCTime -ge $lo -and [long]$_.QPCTime -lt $hi}))
    $shown = @($events.Where({$_.Dropped -eq '0' -and [double]$_.msUntilDisplayed -gt 0}))
    $gpu = @($frames.Where({[long]$_.enter -ge $lo -and [long]$_.enter -lt $hi}))
    $sta = @($wake.Where({[long]$_.sta*$ms/10000 -ge $lo -and [long]$_.sta*$ms/10000 -lt $hi}))
    if (!$shown.Count -or !$gpu.Count -or $sta.Count -lt 2 -or
        $gpu.Where({$_.images -ne $c.images -or $_.publication -ne '2'}).Count) { throw "Invalid dialogue in $name" }

    # Keep application submissions and ETW events separate. A driver can
    # coalesce requests before they reach ETW, especially above refresh.
    Add-Distribution display $shown.msBetweenDisplayChange
    Add-Distribution latency $shown.msUntilDisplayed
    Add-Distribution present $events.msBetweenPresents
    Add-Distribution active $events.msGPUActive
    Add-Distribution call @($gpu.ForEach({([long]$_.returned-[long]$_.enter)/$ms}))
    Add-Distribution acquire @($gpu.ForEach({[long]$_.acquire/$ms}))
    Add-Distribution submit @(for ($i=1; $i -lt $gpu.Count; ++$i) {
        ([long]$gpu[$i].enter-[long]$gpu[$i-1].enter)/$ms
    })
    if ($PhaseOnly) {
        # Match a timer arm only with a wake before the next arm. Discard
        # cancellations instead of attributing the next frame to two timers.
        $arms = @(Import-Csv "$dir/phase.csv")
        $j = 0
        $rows = @(for ($i=1; $i -lt $arms.Count-1; ++$i) {
            $a = $arms[$i-1]
            $b = $arms[$i]
            $now = [long]$b.now
            while ($j -lt $wake.Count -and [long]$wake[$j].sta -lt $now) { ++$j }
            if ($j -eq 0 -or $j -ge $wake.Count) { continue }
            $tick = [long]$wake[$j].sta
            if ($tick -ge [long]$arms[$i+1].now -or [long]$wake[$j-1].sta -lt [long]$a.now -or
                $tick*$ms/10000 -lt $lo -or $tick*$ms/10000 -ge $hi) { continue }
            $offset = [long]$b.target-[long]$b.deadline
            if ($offset -lt 0 -or ($clock -eq 'own' -and $offset -ne 0)) { throw "Invalid alignment in $name" }
            [pscustomobject]@{
                intervalMs=($tick-[long]$wake[$j-1].sta)/10000
                deadlineStepMs=([long]$b.deadline-[long]$a.deadline)/10000
                shiftMs=($offset-([long]$a.target-[long]$a.deadline))/10000
                lateMs=($tick-[long]$b.target)/10000
                oldAgeMs=$(if ([long]$a.blank) { ([long]$a.now-[long]$a.blank)/10000 })
                ageMs=$(if ([long]$b.blank) { ($now-[long]$b.blank)/10000 })
                wasCurrent=Test-CurrentSample $a
                current=Test-CurrentSample $b
                oldPeriod=[long]$a.period; period=[long]$b.period
                newSample=$a.blank -ne $b.blank
            }
        })
        if ($rows.Count -lt $sta.Count*.95) { throw "Too few paired wakeups in $name" }
        $rows | Export-Csv "$dest/$name.csv" -NoTypeInformation
    }

    # A change in the ETW flags is only a temporal association, not
    # proof of either tearing or a display switching its VRR state.
    $changes = 0
    $previous = $null
    foreach ($event in $events) {
        $flags = "$($event.PresentMode)/$($event.SyncInterval)/$($event.AllowsTearing)"
        $changed = $null -ne $previous -and $flags -ne $previous
        if ($changed) { ++$changes }
        if ($changed -or [double]$event.msBetweenDisplayChange -ge 40 -or [double]$event.msBetweenPresents -ge 40) {
            $tails.Add([pscustomobject]@{
                run=$name; elapsedMs=([long]$event.QPCTime-$lo)/$ms; flags=$flags; changed=$changed
                displayMs=$event.msBetweenDisplayChange; presentMs=$event.msBetweenPresents
            })
        }
        $previous = $flags
    }
    if ($Archive) {
        $out = (New-Item "$raw/$name" -ItemType Directory).FullName
        foreach ($file in 'frames','wake','action','cadence') { Copy-Item "$dir/$file.csv" $out }
        if ($PhaseOnly) { Copy-Item "$dir/phase.csv" $out }
        $r.process = '1'
        $r | Export-Csv "$out/range.csv" -NoTypeInformation
        foreach ($p in $pm) { $p.ProcessID = '1'; $p.SwapChainAddress = '1' }
        $pm | Select-Object ProcessID,SwapChainAddress,QPCTime,PresentMode,SyncInterval,AllowsTearing,Dropped,
            msBetweenDisplayChange,msBetweenPresents,msUntilDisplayed,msGPUActive |
            Export-Csv "$out/present.csv" -NoTypeInformation
    }
    $busy = ($events | Measure-Object -Property msGPUActive -Sum).Sum
    [pscustomobject]@{
        run=$name; width=$r.width; height=$r.height; seconds=$seconds; images=$c.images
        vrr="$($c.vrrStart)/$($c.vrrMiddle)/$($c.vrrEnd)"
        submitted=$gpu.Count; etw=$events.Count; dropped=@($events.Where({$_.Dropped -eq '1'})).Count
        shown=$shown.Count; shownFps=[math]::Round($shown.Count/$seconds,2)
        over20=@($shown.Where({[double]$_.msBetweenDisplayChange -gt 20})).Count
        over40=@($shown.Where({[double]$_.msBetweenDisplayChange -ge 40})).Count
        responseMs=([long]$first[0].enter-[long]$action.invoked)/$ms
        cpuMsPerSecond=[math]::Round([double]$c.cpuTicks/10000/$seconds,2)
        gpuMsPerSecond=[math]::Round($busy/$seconds,2)
        gcPauseMs=([long]$sta[-1].pause-[long]$sta[0].pause)/10000
        flagChanges=$changes
        modes=($events | Group-Object PresentMode,SyncInterval,AllowsTearing | ForEach-Object { "$($_.Name) ($($_.Count))" }) -join ' / '
    }
}
$runs | Export-Csv "$dest/runs.csv" -NoTypeInformation
$times | Export-Csv "$dest/timings.csv" -NoTypeInformation
if ($tails.Count) { $tails | Export-Csv "$dest/tails.csv" -NoTypeInformation }
else { '"run","elapsedMs","flags","changed","displayMs","presentMs"' | Set-Content "$dest/tails.csv" -Encoding ASCII }
if ($Archive) {
    Compress-Archive "$raw/*" "$dest/raw.zip"
    (Get-FileHash "$dest/raw.zip").Hash | Set-Content "$dest/raw.sha256" -Encoding ASCII
}

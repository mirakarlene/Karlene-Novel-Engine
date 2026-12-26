# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Source, [Parameter(Mandatory)][string]$Output, [switch]$Archive,
    [switch]$DisplayRun)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
[Threading.Thread]::CurrentThread.CurrentCulture = [cultureinfo]::InvariantCulture
$dest = (New-Item $Output -ItemType Directory).FullName
if ($Archive) { $raw = (New-Item "$dest/raw" -ItemType Directory).FullName }
$times = [Collections.Generic.List[object]]::new()
$details = [Collections.Generic.List[object]]::new()
$pauses = [Collections.Generic.List[object]]::new()

function Add-Distribution([string]$metric, [double[]]$values) {
    $n = $values.Count
    if (!$n) { return }
    [Array]::Sort($values)
    $times.Add([pscustomobject]@{
        run=$name; metric=$metric; n=$n
        min=$values[0]; p50=$values[[math]::Ceiling(.50*$n)-1]
        p95=$values[[math]::Ceiling(.95*$n)-1]; p99=$values[[math]::Ceiling(.99*$n)-1]
        max=$values[-1]; over20ms=$(if ($metric -ne 'deviationNs') { @($values.Where({$_ -gt 20})).Count })
    })
}

# The final player run observes foreground state externally. Keep it separate
# from the nine controls, which do not poll the display driver during motion.
$names = if ($DisplayRun) { 'timing90' }
    else { 'timing1','wake1','wake2','timing2','longwake','lean1','lean2','baseline1','baseline2' }
$runs = foreach ($name in $names) {
    $dir = "$Source/$name"
    $lean = $name -like 'lean*'
    $baseline = $name -like 'baseline*'
    $r = Import-Csv "$dir/range.csv"
    $action = Import-Csv "$dir/action.csv"
    $lo = [long]$r.begin
    $hi = [long]$r.end
    $ms = [double]$r.frequency/1000
    if ($hi -le $lo -or $ms -le 0) { throw "Invalid QPC range in $name" }
    $frames = @(Import-Csv "$dir/frames.csv")
    $wakes = @(Import-Csv "$dir/wake.csv")
    $pm = @()
    if ($name -ne 'longwake') {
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
    }

    $requests = @{}
    $results = @{}
    $segments = @{}
    $status = 'off'
    $files = @('wake','action','frames')
    if ($DisplayRun) {
        $files += 'display-state','cadence'
        $cadence = @(Import-Csv "$dir/cadence.csv")
        if ($cadence.Count -ne 1 -or $cadence[0].mode -ne 'FIFO' -or $cadence[0].clock -ne 'dwm' -or
            $cadence[0].fps -ne '60' -or $hi-$lo -ne 90*[long]$r.frequency) {
            throw 'Expected a 90 second FIFO/dwm run at 60 fps'
        }
        $display = @(Import-Csv "$dir/display-state.csv")
        $sample = 0
        $lastEnd = $lo
        foreach ($s in $display) {
            if ([long]$s.begin -lt $lastEnd -or [long]$s.end -lt [long]$s.begin -or
                $s.foreground -notin '0','1' -or $s.exposed -notmatch '^(-1|[0-5])$') { throw 'Invalid window trace' }
            $lastEnd = [long]$s.end
        }
        if (!$display.Count -or $lastEnd -lt $hi -or [long]$display[0].begin -gt $lo+100*$ms) {
            throw 'Incomplete window trace'
        }
    }
    if ($name -like 'timing*') {
        $files += 'surfaces'
        $surfaces = @(Import-Csv "$dir/surfaces.csv")
        if (!$surfaces.Count) { throw 'Missing surface query' }
        $status = $surfaces[-1].status
        if ($surfaces.Where({[long]$_.status -lt 0}).Count -gt 0) { $status = 'incomplete' }
        foreach ($file in 'requests','feedback','clocks') {
            if (!(Test-Path "$dir/$file.csv")) { continue }
            $files += $file
            foreach ($e in (Import-Csv "$dir/$file.csv")) {
                if ($file -eq 'requests') {
                    if ($requests.ContainsKey($e.enter)) { throw 'Duplicate request' }
                    $requests[$e.enter] = $e
                    continue
                }
                $key = "$($e.generation)/$($e.domains)/$($e.domainId)"
                if ($file -eq 'feedback') {
                    $id = "$($e.generation)/$($e.id)"
                    if ($results.ContainsKey($id)) { throw 'Duplicate feedback' }
                    $results[$id] = $e
                    continue
                }
                # Local clocks have distinct epochs. Only use recent pairs
                # from the same chain, domain version and domain ID.
                if ([long]$e.qpc -le 0 -or [long]$e.deviation -le 0 -or [long]$e.deviation -gt 100000) { continue }
                if (!$segments.ContainsKey($key)) { $segments[$key] = [Collections.Generic.List[object]]::new() }
                $segments[$key].Add($e)
            }
        }
    }

    $gc = 0
    for ($i=1; $i -lt $wakes.Count; ++$i) {
        $a = $wakes[$i-1]
        $b = $wakes[$i]
        $tick = [long]$b.sta * ($ms/10000)
        if ([long]$b.sta -le [long]$a.sta -or [long]$b.pause -lt [long]$a.pause) { throw 'Non-monotonic STA trace' }
        if ($tick -lt $lo -or $tick -ge $hi -or $a.pause -eq $b.pause) { continue }
        ++$gc
        $pauses.Add([pscustomobject]@{
            run=$name; fromMs=[math]::Round([long]$a.sta/10000-$lo/$ms,6); toMs=[math]::Round(($tick-$lo)/$ms,6)
            pause=([long]$b.pause-[long]$a.pause)/10000
            gen0=[int]$b.gen0-[int]$a.gen0; gen1=[int]$b.gen1-[int]$a.gen1; gen2=[int]$b.gen2-[int]$a.gen2
        })
    }

    $i = $j = $pairs = $missing = $rejected = $uncalibrated = 0
    $start = $null
    if (!$lean) {
        $first = $frames.Where({$_.publication -eq '2'}, 'First', 1)
        if (!$first.Count -or [long]$first[0].enter -lt [long]$action.invoked) { throw 'Missing first dialogue' }
        $start = ([long]$first[0].enter-[long]$action.invoked)/$ms
    }
    # The lean control has no in-player Vulkan listener. Anchor it to
    # ETW instead. Do not mix this stream with CPU Vulkan measurements.
    $stream = if ($lean) { $pm } else { $frames }
    $rows = @(for ($k=1; $k -lt $stream.Count; ++$k) {
        $f = $stream[$k]
        $prev = $stream[$k-1]
        if ($lean) {
            $enter = $begin = [long]$f.QPCTime
            $previous = [long]$prev.QPCTime
        } else {
            $enter = [long]$f.enter
            $begin = [long]$f.begin
            $previous = [long]$prev.enter
        }
        if ($enter -lt $lo -or $enter -ge $hi) { continue }
        if ($enter -le $previous -or (!$lean -and ($f.publication -ne '2' -or $begin -gt $enter))) { throw 'Invalid frame' }
        $point = [ordered]@{
            run=$name; index=$k; elapsedMs=($enter-$lo)/$ms
            fromFirstMs=$(if (!$lean) { ($enter-[long]$frames[0].enter)/$ms })
            interval=($enter-$previous)/$ms
            armToDue=$null; late=$null; dispatch=$null; staToBegin=$null; beginToPresent=$null; call=$null
            pauseBefore=$null; pauseAfter=$null; displayInterval=$null; displayLatency=$null
            queueEnd=$null; queueToDisplay=$null; pixelRaw=$null; pixel=$null; deviationNs=$null
        }
        while ($i+1 -lt $wakes.Count -and [long]$wakes[$i+1].sta / 10000 -le $begin/$ms) { ++$i }
        $w = $wakes[$i]
        if ($i -gt 0 -and $i+1 -lt $wakes.Count -and [long]$w.sta/10000 -gt $previous/$ms) {
            $point.pauseBefore = ([long]$w.pause-[long]$wakes[$i-1].pause)/10000
            $point.pauseAfter = ([long]$wakes[$i+1].pause-[long]$w.pause)/10000
            if (!$lean -and !$baseline -and [long]$w.callback -ge [long]$w.armed) {
                $point.armToDue = ([long]$w.due-[long]$w.armed)/10000
                $point.late = ([long]$w.callback-[long]$w.due)/10000
                $point.dispatch = ([long]$w.sta-[long]$w.callback)/10000
            }
            if (!$lean) {
                $point.staToBegin = [math]::Round($begin/$ms-[long]$w.sta/10000,6)
            }
        }
        $event = $null
        if ($lean) { $event = $f }
        else {
            $point.beginToPresent = ($enter-$begin)/$ms
            $point.call = ([long]$f.returned-$enter)/$ms
            while ($j -lt $pm.Count -and [long]$pm[$j].QPCTime -lt $enter) { ++$j }
            $firstCandidate = $j
            $limit = [long]$f.returned+$ms
            if ($k+1 -lt $stream.Count) { $limit = [math]::Min([long]$limit,[long]$stream[$k+1].enter) }
            while ($j -lt $pm.Count -and [long]$pm[$j].QPCTime -lt $limit) { ++$j }
            if ($j -eq $firstCandidate+1) { $event = $pm[$firstCandidate] }
        }
        if ($event -and $event.Dropped -eq '0' -and [double]$event.msUntilDisplayed -gt 0) {
            $point.displayInterval = [double]$event.msBetweenDisplayChange
            $point.displayLatency = ([long]$event.QPCTime-$enter)/$ms + [double]$event.msUntilDisplayed
        }
        if ($DisplayRun) {
            # Last completed observation before presentation. Keep its age
            # visible, as a 20 ms poll cannot certify uninterrupted focus.
            while ($sample+1 -lt $display.Count -and [long]$display[$sample+1].end -le $enter) { ++$sample }
            $s = $display[$sample]
            $known = [long]$s.end -le $enter
            $point.foreground = if ($known) { $s.foreground }
            $point.exposed = if ($known) { $s.exposed }
            $point.ageMs = if ($known) { ($enter-[long]$s.end)/$ms }
            $point.presentMode = if ($event) { $event.PresentMode }
        }
        if (!$lean -and $requests.ContainsKey($f.enter)) {
            $request = $requests[$f.enter]
            if ($request.frame -ne $f.frame) { throw 'Frame mismatch' }
            $report = $results["$($request.generation)/$($request.id)"]
            if (!$report) { ++$missing }
            else {
                ++$pairs
                $key = "$($report.generation)/$($report.domains)/$($report.domainId)"
                $clock = $null
                if ($segments.ContainsKey($key)) {
                    $clock = $segments[$key].Where({[long]$_.qpc -le $enter},'Last',1)
                    if ($clock.Count -gt 0) { $clock = $clock[0] } else { $clock = $null }
                }
                if ($report.domain -eq '3') {
                    if ([long]$report.queueEnd -gt 0) { $point.queueEnd = ([long]$report.queueEnd-$enter)/$ms }
                    if ([long]$report.firstPixel -gt 0) { $point.pixelRaw = ([long]$report.firstPixel-$enter)/$ms }
                } elseif ($report.domain -in '1000208000','1000208001' -and $clock -and
                    $enter-[long]$clock.qpc -le $ms*1000 -and [long]$clock.queue -gt 0 -and [long]$clock.pixel -gt 0) {
                    # Subtract 64-bit local nanosecond stamps before conversion
                    # to floating point. Never subtract different epochs.
                    $shift = ([long]$clock.qpc-$enter)/$ms
                    $point.deviationNs = [long]$clock.deviation
                    if ([long]$report.queueEnd -gt 0) { $point.queueEnd = [math]::Round(([long]$report.queueEnd-[long]$clock.queue)/1e6+$shift,6) }
                    if ([long]$report.firstPixel -gt 0) { $point.pixelRaw = [math]::Round(([long]$report.firstPixel-[long]$clock.pixel)/1e6+$shift,6) }
                } else { ++$uncalibrated }
                # A stage predating its own present request cannot be used
                # as display feedback. Keep the signed observation for audit.
                if ($null -ne $point.queueEnd -and $point.queueEnd -ge 0) {
                    if ($null -ne $point.displayLatency) { $point.queueToDisplay = $point.displayLatency-$point.queueEnd }
                } else { $point.queueEnd = $null }
                if ($null -ne $point.pixelRaw) {
                    if ($point.pixelRaw -lt 0 -or ($null -ne $point.queueEnd -and $point.pixelRaw -lt $point.queueEnd)) { ++$rejected }
                    else { $point.pixel = $point.pixelRaw }
                }
            }
        }
        $row = [pscustomobject]$point
        if ($row.interval -gt 20 -or $row.displayInterval -gt 20 -or $row.pauseBefore -gt 0 -or $row.pauseAfter -gt 0) {
            $details.Add($row)
        }
        $row
    })
    if ($rows.Count -lt 2 -or [long]$wakes[-1].sta / 10000 -lt $hi/$ms) { throw "Short motion trace in $name" }
    foreach ($metric in $rows[0].PSObject.Properties.Name | Select-Object -Skip 4) {
        if ($metric -in 'foreground','exposed','ageMs','presentMode') { continue }
        Add-Distribution $metric @(@($rows.$metric).Where({$null -ne $_}))
    }
    $events = @($pm.Where({[long]$_.QPCTime -ge $lo -and [long]$_.QPCTime -lt $hi}))
    if ($events.Count) {
        Add-Distribution allDisplays @(foreach ($e in $events) {
            if ($e.Dropped -eq '0' -and [double]$e.msUntilDisplayed -gt 0) { [double]$e.msBetweenDisplayChange }
        })
    }
    if ($Archive) {
        $out = (New-Item "$raw/$name" -ItemType Directory).FullName
        $r.process = '1'
        $r | Export-Csv "$out/range.csv" -NoTypeInformation
        foreach ($file in $files) { Copy-Item "$dir/$file.csv" $out }
        if ($pm.Count) {
            foreach ($e in $pm) { $e.ProcessID = '1'; $e.SwapChainAddress = '1' }
            $pm | Select-Object ProcessID,SwapChainAddress,QPCTime,PresentMode,SyncInterval,AllowsTearing,Dropped,
                msBetweenDisplayChange,msUntilDisplayed,msUntilRenderComplete | Export-Csv "$out/present.csv" -NoTypeInformation
        }
    }
    [pscustomobject]@{
        run=$name; width=$r.width; height=$r.height; seconds=($hi-$lo)/($ms*1000)
        origin=$(if ($lean) {'ETW'} else {'Vulkan'}); n=$rows.Count; etw=$events.Count
        drops=@($events.Where({$_.Dropped -eq '1'})).Count; pauses=$gc; status=$status
        paired=$pairs; missing=$missing; uncalibrated=$uncalibrated; rejectedPixel=$rejected; invokeToPresent=$start
    }
}
$runs | Export-Csv "$dest/runs.csv" -NoTypeInformation
$times | Export-Csv "$dest/timings.csv" -NoTypeInformation
$details | Export-Csv "$dest/tails.csv" -NoTypeInformation
$pauses | Export-Csv "$dest/pauses.csv" -NoTypeInformation
if ($Archive) {
    Compress-Archive "$raw/*" "$dest/raw.zip"
    (Get-FileHash "$dest/raw.zip").Hash | Set-Content "$dest/raw.sha256" -Encoding ASCII
}

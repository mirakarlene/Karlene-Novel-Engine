# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Source, [Parameter(Mandatory)][string]$Output,
    [switch]$Archive)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
# Stable decimal separator for archived reports in any Windows locale.
[Threading.Thread]::CurrentThread.CurrentCulture = [cultureinfo]::InvariantCulture
$dest = (New-Item $Output -ItemType Directory).FullName
if ($Archive) { $raw = (New-Item "$dest/raw" -ItemType Directory).FullName }
$times = [Collections.Generic.List[object]]::new()
$window = [Collections.Generic.List[object]]::new()
$switches = [Collections.Generic.List[object]]::new()
$tails = [Collections.Generic.List[object]]::new()
$routes = [Collections.Generic.List[object]]::new()

function Add-Measurement([string]$metric, [double[]]$values) {
    if (!$values.Count) { return }
    [Array]::Sort($values)
    $n = $values.Count
    $times.Add([pscustomobject]@{
        run=$name; metric=$metric; n=$n
        p50=$values[[math]::Ceiling(.50*$n)-1]; p95=$values[[math]::Ceiling(.95*$n)-1]
        p99=$values[[math]::Ceiling(.99*$n)-1]; max=$values[-1]
        over20=@($values.Where({$_ -gt 20})).Count
    })
}

# The directory names describe the observers, not different playback modes.
$runs = foreach ($name in 'plain','capture','second','noetw','dialogue','control','repeat') {
    $dir = "$Source/$name"
    $r = Import-Csv "$dir/range.csv"
    $lo = [long]$r.begin
    $hi = [long]$r.end
    $ms = [double]$r.frequency/1000
    if ($hi -le $lo -or $ms -le 0) { throw "Invalid QPC range in $name" }
    $frames = @(Import-Csv "$dir/frames.csv")
    $pm = @()
    if ($name -ne 'noetw') {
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

    $i = $matched = $ambiguous = $dwm = 0
    $prev = $null
    $previousIndex = -2
    $blanks = [Collections.Generic.HashSet[long]]::new()
    $peak = $null
    $sample = @(for ($j=0; $j -lt $frames.Count; $j++) {
        $f = $frames[$j]
        $enter = [long]$f.enter
        if ($enter -lt $lo -or $enter -ge $hi) { continue }
        if ($f.publication -ne '2' -or [long]$f.begin -gt [long]$f.submitted -or
            [long]$f.submitted -gt $enter -or [long]$f.returned -lt $enter -or
            ($prev -and ($enter -le [long]$prev.returned -or [long]$f.frame -ne 1+[long]$prev.frame))) {
            throw "Invalid Vulkan sequence in $name"
        }
        # Exploratory window from the first series. Anchor to the first
        # presenter call, independent of observer startup and QPC range.
        $elapsed = ($enter-[long]$frames[0].enter)/$ms
        if ($prev -and $elapsed -ge 25000 -and $elapsed -lt 26000) {
            $delta = ([long]$f.begin-[long]$prev.begin)/$ms
            if (!$peak -or $delta -gt $peak.beginInterval) {
                $peak = [pscustomobject]@{
                    run=$name; frame=$f.frame; elapsedMs=$elapsed; beginInterval=$delta
                    sinceReturn=([long]$f.begin-[long]$prev.returned)/$ms
                    previousPresent=([long]$prev.returned-[long]$prev.enter)/$ms
                    currentPresent=([long]$f.returned-$enter)/$ms
                }
            }
        }
        # The driver may present asynchronously. Only count unique timing
        # candidates. Never stretch the window to make missing events match.
        while ($i -lt $pm.Count -and [long]$pm[$i].QPCTime -lt $enter) { $i++ }
        $start = $i
        $limit = [long]$f.returned + $ms
        if ($j+1 -lt $frames.Count) { $limit = [math]::Min([long]$limit, [long]$frames[$j+1].enter) }
        while ($i -lt $pm.Count -and [long]$pm[$i].QPCTime -lt $limit) { $i++ }
        $offset = $null
        if ($i-$start -eq 1) {
            $matched++
            $offset = ([long]$pm[$start].QPCTime-$enter)/$ms
            $event = $pm[$start]
            if ($prev -and $start -eq $previousIndex+1 -and $event.Dropped -eq '0' -and
                $pm[$previousIndex].Dropped -eq '0' -and [double]$event.msBetweenDisplayChange -gt 20) {
                # Compare adjacent candidates only. A long display interval
                # can originate upstream, or from a change in display latency.
                $tails.Add([pscustomobject]@{
                    run=$name; frame=$f.frame; vkInterval=($enter-[long]$prev.enter)/$ms
                    beginInterval=([long]$f.begin-[long]$prev.begin)/$ms
                    present=[double]$event.msBetweenPresents
                    previousLatency=[double]$pm[$previousIndex].msUntilDisplayed
                    latency=[double]$event.msUntilDisplayed; display=[double]$event.msBetweenDisplayChange
                })
            }
            $previousIndex = $start
        } elseif ($i-$start -gt 1) { $ambiguous++ }
        if ([long]$f.period -gt 0) { $dwm++; [void]$blanks.Add([long]$f.blank) }
        [pscustomobject]@{
            fence=[long]$f.wait/$ms; acquire=[long]$f.acquire/$ms
            recordSubmit=([long]$f.submitted-[long]$f.begin-[long]$f.wait-[long]$f.acquire)/$ms
            queuePresent=([long]$f.returned-$enter)/$ms
            vkInterval=$(if ($prev) { ($enter-[long]$prev.enter)/$ms })
            dwmPeriod=$(if ([long]$f.period -gt 0) { [long]$f.period/$ms })
            dwmBlankMinusEnter=$(if ([long]$f.period -gt 0) { ([long]$f.blank-$enter)/$ms })
            etwMinusEnter=$offset
        }
        if ($i-$start -ne 1) { $previousIndex = -2 }
        $prev = $f
    })
    if ($peak) { $window.Add($peak) }
    if ($sample.Count -lt 2 -or [long]$frames[-1].enter -lt $hi) { throw "Short Vulkan trace in $name" }
    foreach ($metric in $sample[0].PSObject.Properties.Name) {
        Add-Measurement $metric @(@($sample.$metric).Where({$null -ne $_}))
    }

    # Calculate ETW distributions independently, including events outside
    # the candidate windows. Dropped frames do not have a display timestamp.
    $events = @($pm.Where({[long]$_.QPCTime -ge $lo -and [long]$_.QPCTime -lt $hi}))
    $shown = @($events.Where({$_.Dropped -eq '0' -and [double]$_.msUntilDisplayed -gt 0}))
    if ($pm.Count -and !$shown.Count) { throw "Missing display timing in $name" }
    foreach ($g in ($events | Group-Object PresentMode,Runtime,SyncInterval,AllowsTearing,Dropped)) {
        $routes.Add([pscustomobject]@{run=$name; route=$g.Name; n=$g.Count})
    }
    # These are driver-visible ETW flags, not Vulkan present modes.
    for ($k=1; $k -lt $events.Count; $k++) {
        $p = $events[$k]
        $lastEvent = $events[$k-1]
        if ($lastEvent.SyncInterval -eq $p.SyncInterval -and $lastEvent.AllowsTearing -eq $p.AllowsTearing -and
            $lastEvent.PresentMode -eq $p.PresentMode) { continue }
        $switches.Add([pscustomobject]@{
            run=$name; eventIndex=$k; elapsedMs=([long]$p.QPCTime-$lo)/$ms
            before="$($lastEvent.SyncInterval)/$($lastEvent.AllowsTearing) $($lastEvent.PresentMode)"
            after="$($p.SyncInterval)/$($p.AllowsTearing) $($p.PresentMode)"
            present=[double]$p.msBetweenPresents; ready=[double]$p.msUntilRenderComplete
            latency=[double]$p.msUntilDisplayed; display=[double]$p.msBetweenDisplayChange; dropped=$p.Dropped
        })
    }
    if ($shown.Count) {
        Add-Measurement etwInterval $events.msBetweenPresents
        Add-Measurement displayInterval $shown.msBetweenDisplayChange
        Add-Measurement toDisplayed $shown.msUntilDisplayed
        $ready = @($shown.Where({[double]$_.msUntilRenderComplete -gt 0}))
        if ($ready.Count) { Add-Measurement toReady $ready.msUntilRenderComplete }
        Add-Measurement readyToDisplay @(foreach ($e in $ready) {
            $delay = [double]$e.msUntilDisplayed - [double]$e.msUntilRenderComplete
            if ($delay -ge 0) { [math]::Round($delay,6) }
        })
    }
    $ties = $same = $one = $two = $three = 0
    $capture = @()
    $changed = 0
    if ($name -in 'capture','dialogue','repeat') {
        if ((Get-Content "$dir/interval.txt" -Raw).Trim() -ne '0') { throw 'WGC interval was limited' }
        $capture = @(Import-Csv "$dir/display.csv" | Where-Object {
            $tick = [long]$_.time100ns * ($ms/10000)
            $tick -ge $lo -and $tick -lt $hi
        })
        if ($capture.Count -lt 2) { throw 'Missing capture data' }
        $intervals = @(for ($k=1; $k -lt $capture.Count; $k++) {
            $delta = [long]$capture[$k].time100ns-[long]$capture[$k-1].time100ns
            if ($delta -lt 0) { throw 'Non-monotonic capture' }
            # Different captured images can share a DWM timestamp. Preserve
            # the zero interval and count it explicitly rather than deduplicate.
            if ($delta -eq 0) { $ties++ }
            $delta/10000
        })
        Add-Measurement captureInterval $intervals
        if ($name -in 'dialogue','repeat') {
            # Count changes rather than assuming that each capture was new.
            # Equal hashes alone cannot distinguish rounding from repeats.
            $lastChange = [long]$capture[0].time100ns
            $changes = @(for ($k=1; $k -lt $capture.Count; $k++) {
                if ($capture[$k].hash -eq $capture[$k-1].hash) { continue }
                ([long]$capture[$k].time100ns-$lastChange)/10000
                $lastChange = [long]$capture[$k].time100ns
            })
            $changed = $changes.Count
            if (!$changed) { throw 'No motion observed in dialogue' }
            Add-Measurement changedInterval $changes
        }
        # A WGC timestamp can equal a global DWM blank sampled by KNE.
        # This is clock evidence only, not a way to identify image contents.
        $same = @($capture.Where({$blanks.Contains([long]$_.time100ns)})).Count
        if ($dwm -gt 0) {
            $period = ($sample.dwmPeriod | Measure-Object -Average).Average
            foreach ($value in $intervals) {
                switch ([math]::Round($value/$period)) {
                    1 { $one++ }
                    2 { $two++ }
                    3 { $three++ }
                }
            }
        }
    }
    if ($Archive) {
        # Only numeric game timings, ETW metrics, capture clock and dialogue hashes.
        # Remove process identity, swapchain addresses and sampled pixels.
        $out = (New-Item "$raw/$name" -ItemType Directory).FullName
        $r.process = '1'
        $r | Export-Csv "$out/range.csv" -NoTypeInformation
        Copy-Item "$dir/frames.csv" $out
        if ($pm.Count) {
            foreach ($e in $pm) { $e.ProcessID = '1'; $e.SwapChainAddress = '1' }
            $pm | Select-Object -Property * -ExcludeProperty Application | Export-Csv "$out/present.csv" -NoTypeInformation
        }
        if ($capture.Count) {
            $fields = if ($name -in 'dialogue','repeat') { 'time100ns','hash' } else { 'time100ns' }
            $capture | Select-Object $fields | Export-Csv "$out/display.csv" -NoTypeInformation
            Copy-Item "$dir/interval.txt" $out
        }
    }
    [pscustomobject]@{
        run=$name; width=$r.width; height=$r.height; seconds=($hi-$lo)/($ms*1000)
        images=($frames.images | Sort-Object -Unique) -join '/'; vk=$sample.Count; dwm=$dwm
        etw=$events.Count; candidates=$matched; ambiguous=$ambiguous; shown=$shown.Count
        dropped=@($events.Where({$_.Dropped -eq '1'})).Count; wgc=$capture.Count
        changes=$changed; equalTimes=$ties; sampledBlank=$same; wgcOne=$one; wgcTwo=$two; wgcThree=$three
    }
}
$runs | Export-Csv "$dest/runs.csv" -NoTypeInformation
$times | Export-Csv "$dest/timings.csv" -NoTypeInformation
$window | Export-Csv "$dest/window.csv" -NoTypeInformation
$switches | Export-Csv "$dest/switches.csv" -NoTypeInformation
$tails | Export-Csv "$dest/tails.csv" -NoTypeInformation
$routes | Export-Csv "$dest/routes.csv" -NoTypeInformation
if ($Archive) {
    Compress-Archive "$raw/*" "$dest/raw.zip"
    (Get-FileHash "$dest/raw.zip").Hash | Set-Content "$dest/raw.sha256" -Encoding ASCII
}

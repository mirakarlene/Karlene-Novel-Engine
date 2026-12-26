# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Source, [Parameter(Mandatory)][string]$Output,
    [switch]$Archive, [switch]$Replay)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
[Threading.Thread]::CurrentThread.CurrentCulture = [cultureinfo]::InvariantCulture
$dest = (New-Item $Output -ItemType Directory).FullName
if ($Replay) {
    if ($Archive -or (Get-FileHash "$Source/raw.zip").Hash -ne (Get-Content "$Source/raw.sha256" -Raw).Trim()) {
        throw 'Invalid replay options or archive digest'
    }
    Expand-Archive -LiteralPath "$Source/raw.zip" -DestinationPath "$dest/raw"
    $Source = "$dest/raw"
}
$events = [Collections.Generic.List[object]]::new()
$states = [Collections.Generic.List[object]]::new()
$expectedRuns = foreach ($clock in 'dwm','own') {
    foreach ($test in '','Cover','Focus','Silent') {
        foreach ($index in 1,2) { "$clock$test$index" }
    }
}
foreach ($name in $expectedRuns) {
    if (!(Test-Path -LiteralPath "$Source/$name/range.csv")) { throw "Missing run $name" }
}

# The reference captures predate display-state.csv. Never interpolate
# driver status between the three sparse NVAPI polls of the old harness.
$runs = foreach ($folder in Get-ChildItem $Source -Directory | Sort-Object Name) {
    $name = $folder.Name
    $dir = $folder.FullName
    if ($name -notin $expectedRuns -and $name -notin 'dialogue','repeat','before','control') { continue }
    $r = Import-Csv "$dir/range.csv"
    $lo = [long]$r.begin
    $hi = [long]$r.end
    $ms = [double]$r.frequency/1000
    $pm = @(Import-Csv "$dir/present.csv")
    $vk = @(Import-Csv "$dir/frames.csv")
    if ($ms -le 0 -or $hi -le $lo -or $pm.Count -lt 3 -or $vk.Count -lt 3 -or
        [long]$pm[0].QPCTime -ge $lo -or [long]$pm[-1].QPCTime -lt $hi -or
        [long]$vk[0].enter -gt $lo -or [long]$vk[-1].enter -lt $hi) { throw "Incomplete capture $name" }
    $last = 0L
    foreach ($f in $vk) {
        if ([long]$f.enter -lt $last -or [long]$f.returned -lt [long]$f.enter) { throw "Invalid Vulkan times $name" }
        $last = [long]$f.returned
    }
    $live = $name -in $expectedRuns
    $status = @()
    $gcMs = $null
    $previous = $null
    $cover = $away = $edges = $maxPoll = $maxRead = 0
    $focus = [Collections.Generic.List[object]]::new()
    $visibility = [Collections.Generic.List[string]]::new()
    if ($live) {
        $c = Import-Csv "$dir/cadence.csv"
        $status = @(Import-Csv "$dir/display-state.csv")
        # STA and cumulative GC pause use 100 ns units. Bracket the entire
        # measured range to include a pause across either boundary.
        $wake = @(Import-Csv "$dir/wake.csv")
        $first = $wake.Where({ [long]$_.sta*$ms/10000 -le $lo }, 'Last', 1)
        $end = $wake.Where({ [long]$_.sta*$ms/10000 -ge $hi }, 'First', 1)
        if (!$first.Count -or !$end.Count) { throw "Missing STA samples $name" }
        $gcMs = ([long]$end[0].pause-[long]$first[0].pause)/10000
        if ($c.mode -ne 'FIFO' -or $c.fps -ne '60' -or $c.clock -ne $name.Substring(0,3) -or $c.holdSample -ne '0' -or
            ($hi-$lo) -ne 16000*$ms -or !$status.Count -or [long]$status[-1].end -lt $hi) {
            throw "Unexpected switch experiment $name"
        }
        $last = $lo
        foreach ($s in $status) {
            if ([long]$s.begin -lt $last -or [long]$s.end -lt [long]$s.begin -or
                $s.flags -notmatch '^(unknown|[0-9]|[12][0-9]|3[01])$' -or $s.foreground -notin '0','1' -or
                $s.exposed -notmatch '^(-1|[0-5])$') { throw "Invalid probe $name" }
            $maxPoll = [math]::Max([double]$maxPoll,([long]$s.end-$last)/$ms)
            $maxRead = [math]::Max([double]$maxRead,([long]$s.end-[long]$s.begin)/$ms)
            if ($s.exposed -eq '4') { $cover++ }
            if ($s.foreground -eq '0') { $away++ }
            if (!$previous -or $previous.flags -ne $s.flags -or $previous.foreground -ne $s.foreground -or
                $previous.exposed -ne $s.exposed) {
                if ($previous -and $previous.flags -ne $s.flags) { $edges++ }
                # The read can block. Bound a change by both calls, not the
                # requested Task.Delay, and keep the first observation too.
                $start = if ($previous) { [long]$previous.begin } else { $lo }
                $state = [pscustomobject]@{run=$name; fromMs=($start-$lo)/$ms; toMs=([long]$s.end-$lo)/$ms
                    flags=$s.flags; foreground=$s.foreground; exposed=$s.exposed}
                $states.Add($state)
                if ($previous -and $previous.foreground -ne $s.foreground) { $focus.Add($state) }
                if (!$previous -or $previous.exposed -ne $s.exposed) { $visibility.Add($s.exposed) }
            }
            $last = [long]$s.end
            $previous = $s
        }
    }
    # Validate the intervention separately from its performance outcome.
    # If e.g. focus moved elsewhere, do not report a passive control.
    if ($live) {
        $active = $name -match 'Focus|Silent'
        $expected = if ($active -or $name -match 'Cover') { '54545' } else { '5' }
        if (($visibility -join '') -ne $expected -or ($active -and ($focus.Count -ne 4 -or !$away)) -or
            (!$active -and $away) -or $status[0].foreground -ne '1' -or $maxPoll -gt 200) {
            throw "Unexpected focus, coverage or polling gap in $name"
        }
    }

    # The ETW stream is DXGI. Reconstruct the interval from adjacent
    # displayed events. A Vulkan frame index is not an ETW event index.
    $last = 0L
    $previous = $null
    $gaps = [Collections.Generic.List[double]]::new()
    $changes = $long = $dropped = $extra = 0
    foreach ($p in $pm) {
        $at = [long]$p.QPCTime
        if (!$p.SwapChainAddress -or !$p.ProcessID -or $p.ProcessID -ne $r.process -or
            $p.SwapChainAddress -ne $pm[0].SwapChainAddress -or
            $at -le $last -or $p.Dropped -notin '0','1') { throw "Mixed or unordered stream $name" }
        $last = $at
        if ($p.Dropped -eq '1') {
            if ($at -ge $lo -and $at -lt $hi) { $dropped++ }
            continue
        }
        if ($at -ge $lo -and $at -lt $hi) {
            if (!$previous) { throw "Missing previous display $name" }
            $gap = [double]$p.msBetweenDisplayChange
            $latency = [double]$p.msUntilDisplayed
            $ready = [double]$p.msUntilRenderComplete
            $from = [long]$previous.QPCTime + [double]$previous.msUntilDisplayed*$ms
            $to = $at + $latency*$ms
            if ($gap -le 0 -or !$p.msUntilRenderComplete -or !$p.msInPresentAPI -or
                [math]::Abs(($to-$from)/$ms-$gap) -gt .001) { throw "Invalid display interval $name $at" }
            $gaps.Add($gap)
            $old = "$($previous.SyncInterval)/$($previous.AllowsTearing)"
            $new = "$($p.SyncInterval)/$($p.AllowsTearing)"
            $changed = $old -ne $new -or $previous.PresentMode -ne $p.PresentMode
            if ($changed) { $changes++ }
            if ($gap -ge 40) { $long++; if (!$changed) { $extra++ } }
            if ($changed -or $gap -ge 40) {
                # Count only complete calls inside the gap. A blocked return
                # may overlap its end and is included in maxVkMs separately.
                $overlap = @($vk.Where({ [long]$_.enter -lt $to -and [long]$_.returned -ge $from }))
                $complete = @($overlap.Where({ [long]$_.enter -ge $from -and [long]$_.returned -lt $to }))
                $maxVk = if ($overlap.Count) {
                    ($overlap | ForEach-Object { ([long]$_.returned-[long]$_.enter)/$ms } | Measure-Object -Maximum).Maximum
                }
                # Associate by a bounded time window, never by ordinal.
                # Leave unmatched switches and historical observations blank.
                $time = ($at-$lo)/$ms
                $edge = @($focus.Where({ $time -ge $_.fromMs-100 -and $time -le $_.toMs+100 }))
                if ($edge.Count -gt 1) { throw "Ambiguous focus transition $name" }
                $direction = if ($edge.Count) { if ($edge[0].foreground -eq '1') { 'return' } else { 'leave' } }
                $events.Add([pscustomobject]@{
                    run=$name; atMs=$time; changed=$changed; before=$old; after=$new; focus=$direction
                    fromMs=$(if ($edge.Count) { $edge[0].fromMs }); toMs=$(if ($edge.Count) { $edge[0].toMs })
                    oldMode=$previous.PresentMode; newMode=$p.PresentMode
                    displayMs=$gap; sendMs=($at-[long]$previous.QPCTime)/$ms
                    previousLatencyMs=[double]$previous.msUntilDisplayed; latencyMs=$latency
                    apiMs=[double]$p.msInPresentAPI; readyMs=$ready; afterReadyMs=[math]::Round($latency-$ready,4)
                    vkCompleted=$complete.Count; maxVkMs=$maxVk
                })
            }
        }
        $previous = $p
    }
    if (!$gaps.Count) { throw "No display samples in $name" }
    $gaps.Sort()
    [pscustomobject]@{
        run=$name; shown=$gaps.Count; dropped=$dropped; p95Ms=$gaps[[math]::Ceiling(.95*$gaps.Count)-1]
        maxMs=$gaps[-1]; switches=$changes; ge40=$long; ge40NoSwitch=$extra
        polls=$status.Count; maxPollMs=$maxPoll; maxReadMs=$maxRead; statusChanges=$edges
        coveredSamples=$cover; backgroundSamples=$away; gcMs=$gcMs
    }
    if ($Archive) {
        $out = (New-Item "$dest/raw/$name" -ItemType Directory -Force).FullName
        $r.process = '1'
        $r | Export-Csv "$out/range.csv" -NoTypeInformation
        $vk | Select-Object enter,returned | Export-Csv "$out/frames.csv" -NoTypeInformation
        foreach ($p in $pm) { $p.ProcessID = '1'; $p.SwapChainAddress = '1' }
        $pm | Select-Object ProcessID,SwapChainAddress,QPCTime,PresentMode,SyncInterval,AllowsTearing,Dropped,
            msBetweenDisplayChange,msUntilDisplayed,msUntilRenderComplete,msInPresentAPI |
            Export-Csv "$out/present.csv" -NoTypeInformation
        if ($live) {
            $wake | Select-Object sta,pause | Export-Csv "$out/wake.csv" -NoTypeInformation
            foreach ($file in 'display-state','cadence') { Copy-Item "$dir/$file.csv" $out }
        }
    }
}
# A stable presentation path may have no switches at all. Summarize
# only measured changes and never count the four references as new data.
$switches = @($events.Where({ $_.run -in $expectedRuns -and $_.changed }))
$summary = foreach ($pattern in '.','Focus','Silent','^dwm','^own') {
    $subset = @($switches.Where({ $_.run -match $pattern }))
    if (!$subset.Count) { continue }
    foreach ($metric in 'displayMs','readyMs','afterReadyMs','vkCompleted','maxVkMs') {
        $values = [double[]]@($subset | ForEach-Object { if ($null -ne $_.$metric) { $_.$metric } })
        if (!$values.Count) { continue }
        [array]::Sort($values)
        $n = $values.Count
        $median = ($values[[math]::Floor(($n-1)/2)]+$values[[math]::Floor($n/2)])/2
        [pscustomobject]@{pattern=$pattern; metric=$metric; n=$n; min=$values[0]; median=$median; max=$values[-1]}
    }
}
@($summary) | Export-Csv "$dest/summary.csv" -NoTypeInformation
$runs | Export-Csv "$dest/runs.csv" -NoTypeInformation
$events | Export-Csv "$dest/events.csv" -NoTypeInformation
$states | Export-Csv "$dest/states.csv" -NoTypeInformation
if ($Archive) {
    Compress-Archive "$dest/raw/*" "$dest/raw.zip"
    (Get-FileHash "$dest/raw.zip").Hash | Set-Content "$dest/raw.sha256" -Encoding ASCII
}

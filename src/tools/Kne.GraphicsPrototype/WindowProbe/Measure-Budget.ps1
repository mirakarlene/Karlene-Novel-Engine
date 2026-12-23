# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Reduce one series after all clients have exited. Only relative QPC
# offsets, counters and logical ids go into the checked-in tables.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Source,[Parameter(Mandatory)][string]$Output,[string]$Continuation)
$ErrorActionPreference='Stop'
[Threading.Thread]::CurrentThread.CurrentCulture=[Globalization.CultureInfo]::InvariantCulture
$root=(Resolve-Path $Source).Path
$out=(New-Item -ItemType Directory -Path $Output).FullName
$intervals=[Collections.Generic.List[object]]::new()
$memory=[Collections.Generic.List[object]]::new()
$actions=[Collections.Generic.List[object]]::new()
$pools=[Collections.Generic.List[object]]::new()
$frames=[Collections.Generic.List[string]]::new()
$frames.Add('id,frame,phase,start100ns,submit100ns,end100ns,layoutMs,compileMs,waitMs,acquireMs,recordMs,presentMs,gpuMs')
function Get-Rank($values,$fraction) {
    if (!$values.Count) { return }
    $sorted=@($values | Sort-Object)
    $sorted[[math]::Ceiling($fraction*$sorted.Count)-1]
}
function Get-Gaps($times) {
    for ($i=1;$i -lt $times.Count;$i++) {
        if ($times[$i] -le $times[$i-1]) { throw "Non-monotone trace $id" }
        ($times[$i]-$times[$i-1])/10000
    }
}
function Add-Counters($step,$role,$ws,$priv,$dedicated,$shared,$allocated,$cpu,$gen0,$gen1,$gen2) {
    $memory.Add([pscustomobject]@{id=$id;step=$step;role=$role;ws=$ws;private=$priv;dedicated=$dedicated;shared=$shared
        allocated=$allocated;cpuMs=$cpu;gen0=$gen0;gen1=$gen1;gen2=$gen2})
}
function Get-MiB($value) { if ($null -ne $value) { $value/1MB } }
$steps='dialogue','motion','choice','main','overlay','lines','strong','restore','after','menu'
$order=Get-Content "$root/order.txt"
$playback=(Test-Path "$root/mode.txt") -and (Get-Content "$root/mode.txt") -eq 'replay'
if ($playback) {
    # Full/Run stores standalone WPF runs by id. Do not mix them into
    # live pairs: there is no worker, observer or matched process start.
    if ($Continuation -or ($order -join ' ') -ne '1-wpf 2-wpf 3-wpf 4-wpf 5-wpf') { throw 'Incomplete WPF playback' }
    $order=$order -replace '-',' '
}
if ($Continuation) {
    # Never join an interrupted pair to a later run. Replace the whole
    # round and let Compare-Budget reject missing or reordered members.
    $Continuation=(Resolve-Path $Continuation).Path
    $tail=@(Get-Content "$Continuation/order.txt")
    $first=[int]($tail[0].Split(' ')[0])
    $order=@($order | Where-Object { [int]($_.Split(' ')[0]) -lt $first }) + $tail
}
# A continuation can come from another process or observer build.
# Do not aggregate two capture intervals in the same live series.
$protocols = [Collections.Generic.HashSet[string]]::new()
$summary=foreach ($line in $order) {
    $round,$api=$line.Split(' ')
    $id="$round-$api"
    $base=if ($Continuation -and [int]$round -ge $first) { $Continuation } else { $root }
    $path=if ($playback) { "$base/$id" } else { "$base/$round/$api" }
    if (Test-Path "$path/display.csv") {
        $mode = if (Test-Path "$path/interval.txt") { 'every-update' } else { 'default' }
        [void]$protocols.Add($mode)
        if ($protocols.Count -gt 1) { throw 'Mixed WGC capture intervals' }
    }
    if (Test-Path "$path/positions.csv") {
        $positions=Import-Csv "$path/positions.csv"
        Copy-Item "$path/positions.csv" "$out/$id.csv"
        $seen=@($positions | Where-Object kind -eq 'observed')
        $issued=@($positions | Where-Object kind -eq 'predicted')
        # A late sample can still show the calibration bar (x=20).
        $seen=$seen | Where-Object x -ne 20
        [pscustomobject]@{id=$id;issued=$issued.Count-1;samples=$seen.Count;changed=@($seen.x | Select-Object -Unique).Count}
        continue
    }
    $stats=[ordered]@{id=$id;readyMs=$null;openMs=$null;failedVkMs=$null;decodeSetupMs=$null;dialogueMs=$null
        replyMs=$null;publishMs=$null;visibleMs=$null;seconds=10;sent=0;send50=$null;send95=$null;send99=$null;sendMax=$null
        sendOver16=$null;sendOver33=$null
        samples=$null;repeats=$null;changedHz=$null;p50=$null;p95=$null;p99=$null;max=$null;over16=$null;over33=$null
        gpu95=$null;record95=$null;cpuMs=$null;allocMiB=$null;gen0=$null;gen1=$null;gen2=$null
        wsMiB=$null;privateMiB=$null;dedicatedMiB=$null;sharedMiB=$null;transitionMiB=$null;peakTargetsMiB=$null
        wpfUploadBytes=$null;wpfReadbackBytes=$null;textureUploads=$null;textureBytes=$null;capturesAfterControl=$null}
    $changes=@()
    $observed=@()
    if ($api -eq 'wpf') {
        $c=Get-Content "$path/timing.json" -Raw | ConvertFrom-Json
        if ($playback) {
            $sent=Get-Content "$path/playback.json" -Raw | ConvertFrom-Json
            if ($sent.Count -lt 2 -or $sent[0] -ge 5000000 -or $sent[-1] -le 95000000 -or
                $sent[-1] -ge 100000000 -or ($c | Where-Object workerWs)) { throw "Invalid playback $id" }
        } else {
            $m=Get-Content "$path/motion.json" -Raw | ConvertFrom-Json
            $sent=$m.submits
            $changes=$m.changes
            if ($m.duration100ns -ne 100000000 -or $m.samples -ne $changes.Count+$m.repeated) { throw $id }
            foreach ($k in 'visibleMs','publishMs','samples','cpuMs','gen0','gen1','gen2') { $stats[$k]=$m.$k }
            $stats.allocMiB=$m.allocated/1MB
            $stats.repeats=$m.repeated
            $stats.wpfUploadBytes=$m.uploaded
            $stats.wpfReadbackBytes=$m.readback
        }
        $stats.dialogueMs=($c | Where-Object step -eq 'dialogue').ms
        $stats.openMs=($c | Where-Object step -eq 'opening').ms
        foreach ($s in $c) {
            Add-Counters $s.step wpf $s.ws $s.priv $s.dedicated $s.shared $s.allocated $s.cpu $s.gen0 $s.gen1 $s.gen2
            if ($s.workerWs) { Add-Counters $s.step worker $s.workerWs $s.workerPrivate $null $null $null $s.workerCpu }
            $actions.Add([pscustomobject]@{id=$id;step=$s.step;replyMs=$null;confirmMs=$null;graphMs=$null;submitMs=$null;completeMs=$s.ms})
        }
        $effect=$c | Where-Object step -eq 'lines'
        $stats.sharedMiB=Get-MiB $effect.shared
    } else {
        $d=Get-Content "$path/budget.json" -Raw | ConvertFrom-Json
        if ($d.phases) { throw "Stamped captures include extra drawing. Use Measure-Stamp.ps1 for $id" }
        if (!$d.Balanced -or $d.mode -ne $api -or $d.stats.Uploads -ne 3 -or $d.end-$d.start -ne 10000000*$d.seconds) { throw $id }
        $stats.openMs=$d.open/10000
        $stats.decodeSetupMs=$d.decodeAndSetup/10000
        if ($api -eq 'reserve') { $stats.failedVkMs=($d.opens[1]-$d.opens[0])/10000 }
        $stats.dialogueMs=$d.commands[0].submit/10000
        $stats.seconds=$d.seconds
        $stats.publishMs=($d.published-$d.trigger)/10000
        $stats.peakTargetsMiB=$d.stats.PeakTargets/1MB
        $stats.textureUploads=$d.stats.Uploads
        $stats.textureBytes=$d.stats.UploadedBytes
        # A run fails before writing budget.json if the counter changes.
        $stats.capturesAfterControl=0
        if ($d.live) {
            $roles=Get-Content "$path/roles.json" -Raw | ConvertFrom-Json
            $stats.readyMs=$roles.readyMs
            $stats.replyMs=$d.commands[5].reply/10000
            foreach ($s in $roles.samples) {
                Add-Counters $steps[$s.version-1] host $s.hostWs $s.hostPrivate $null $null $null $s.hostCpuMs
                Add-Counters $steps[$s.version-1] worker $s.workerWs $s.workerPrivate $null $null $null $s.workerCpuMs
            }
            $last=$null
            $before=$null
            foreach ($point in Import-Csv "$path/display.csv") {
                $at=[long]$point.time100ns
                if ($at -lt $d.trigger) { $before=$point.hash }
                if ($at -ge $d.published -and $point.hash -ne $before -and $null -eq $stats.visibleMs) {
                    $stats.visibleMs=($at-$d.trigger)/10000
                }
                if ($at -ge $d.start -and $at -lt $d.end) {
                    $observed+=$at-$d.start
                    if ($last -ne $point.hash) { $changes+=$at-$d.start }
                }
                $last=$point.hash
            }
            if (!$before -or !$stats.visibleMs -or $changes.Count -lt 2 -or $changes[0] -gt 5000000 -or
                $changes[-1] -lt ($d.end-$d.start-5000000)) { throw "Incomplete sensor $id" }
            $stats.samples=$observed.Count
            $stats.repeats=$observed.Count-$changes.Count
        }
        foreach ($a in $d.commands) {
            $actions.Add([pscustomobject]@{id=$id;step=$steps[$a.version-1];replyMs=($a.reply/10000);confirmMs=($a.confirm/10000)
                graphMs=($a.graph/10000);submitMs=($a.submit/10000);completeMs=($a.paint/10000)})
        }
        foreach ($s in $d.memory) {
            Add-Counters $s.point client $s.ws $s.priv $null $null $s.allocated $s.cpuMs $s.gen0 $s.gen1 $s.gen2
            $pool=[ordered]@{id=$id;step=$s.point;sinceEntry100ns=$s.at}
            foreach ($value in $s.resources.PSObject.Properties) { $pool[$value.Name]=$value.Value }
            $pools.Add([pscustomobject]$pool)
        }
        $end=$d.memory | Where-Object point -eq 'end'
        $begin=$d.memory | Where-Object point -eq 'start'
        foreach ($key in 'cpuMs','gen0','gen1','gen2') { $stats[$key]=$end.$key-$begin.$key }
        $stats.allocMiB=($end.allocated-$begin.allocated)/1MB
        foreach ($k in 'before','step1','step6','effectEnd','step7','step8','transition','step10','closed') {
            $s=Get-Content "$path/$k.json" -Raw | ConvertFrom-Json
            Add-Counters $k client $s.ws $s.priv $s.dedicated $s.sharedBytes $s.allocated $s.cpuMs
            if ($k -eq 'step6') { $effect=$s; $stats.sharedMiB=Get-MiB $s.sharedBytes }
            if ($k -eq 'transition') { $stats.transitionMiB=Get-MiB $s.dedicated }
        }
        foreach ($f in $d.raw) {
            $frames.Add((@($id,$f.Frame,$f.Phase,$f.begin,$f.sent,$f.returned,$f.layout,$f.compile,$f.wait,$f.acquire,$f.record,$f.present,$f.gpu) -join ','))
        }
        $moving=@($d.raw | Where-Object { $_.sent -ge 0 -and $_.sent -lt ($d.end-$d.start) })
        $sent=$moving.sent
        $stats.gpu95=Get-Rank $moving.gpu .95
        $stats.record95=Get-Rank $moving.record .95
    }
    $stats.wsMiB=Get-MiB $effect.ws
    $stats.privateMiB=Get-MiB $effect.priv
    $stats.dedicatedMiB=Get-MiB $effect.dedicated
    $gaps=@(Get-Gaps $sent)
    if (!$gaps.Count) { throw "No submission intervals $id" }
    $stats.sent=$sent.Count
    $stats.send50=Get-Rank $gaps .50
    $stats.send95=Get-Rank $gaps .95
    $stats.send99=Get-Rank $gaps .99
    $stats.sendMax=Get-Rank $gaps 1
    $stats.sendOver16=100*@($gaps | Where-Object { $_ -gt 16.67 }).Count/$gaps.Count
    $stats.sendOver33=100*@($gaps | Where-Object { $_ -gt 33.33 }).Count/$gaps.Count
    if ($changes.Count) {
        $gaps=@(Get-Gaps $changes)
        $stats.changedHz=$changes.Count/$stats.seconds
        $stats.p50=Get-Rank $gaps .50
        $stats.p95=Get-Rank $gaps .95
        $stats.p99=Get-Rank $gaps .99
        $stats.max=Get-Rank $gaps 1
        $stats.over16=100*@($gaps | Where-Object { $_ -gt 16.67 }).Count/$gaps.Count
        $stats.over33=100*@($gaps | Where-Object { $_ -gt 33.33 }).Count/$gaps.Count
    }
    $intervals.Add([pscustomobject]@{id=$id;submits100ns=$sent -join ' ';changes100ns=$changes -join ' ';samples100ns=$observed -join ' '})
    [pscustomobject]$stats
}
if ($protocols.Count) { $protocols | Set-Content "$out/capture.txt" }
$summary | Export-Csv "$out/runs.csv"
if ($intervals.Count) {
    $intervals | Export-Csv "$out/intervals.csv"
    $memory | Export-Csv "$out/memory.csv"
    $actions | Export-Csv "$out/actions.csv"
    if ($frames.Count -gt 1) { $frames | Set-Content "$out/frames.csv" }
    if ($pools.Count) { $pools | Export-Csv "$out/pools.csv" }
}

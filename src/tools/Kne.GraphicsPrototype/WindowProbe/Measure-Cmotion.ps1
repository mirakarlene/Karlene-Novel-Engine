# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Validate complete triples before writing a publishable, process-ID-free report.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Source, [Parameter(Mandatory)][string]$Output)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
[Threading.Thread]::CurrentThread.CurrentCulture = [cultureinfo]::InvariantCulture
$machine = Get-Content "$Source/machine.json" -Raw | ConvertFrom-Json
$base = "$PSScriptRoot/../../../../docs/architecture/phase-5"
$scene = Get-Content "$base/references/Cmotion-1280/scene.json" -Raw | ConvertFrom-Json
if ((Get-Content "$Source/template/Cmotion.sha256") -ne $scene.input) { throw 'Unexpected WPF fixture' }
$plan = foreach ($round in 1..5) {
    $order = 'wpf','vk','gl'
    if (($round % 2 -eq 0) -xor $machine.reverse) { [array]::Reverse($order) }
    foreach ($api in $order) { "$round $api first"; "$round $api run" }
}
if ((Get-Content "$Source/order.txt" -Raw).Replace("`r",'').TrimEnd() -cne ($plan -join "`n")) { throw 'Missing or reordered run' }
function Get-Percentile($series, $fraction) {
    $sorted = @($series | Sort-Object)
    if (!$sorted.Count) { throw 'Empty sample' }
    $sorted[[math]::Ceiling($fraction * $sorted.Count)-1]
}
function Get-Median($data) {
    $sorted = @($data | Sort-Object)
    if ($sorted.Count -ne 5) { throw 'Expected five rounds' }
    $sorted[2]
}
function Read-Rows($path,$columns) {
    $files = @(Get-Item $path)
    if ($files.Count -ne 1) { throw "Ambiguous $path" }
    Import-Csv $files[0].FullName -Header $columns.Split(',')
}
function ConvertTo-MiB($bytes) {
    if ($null -ne $bytes -and "$bytes" -ne '') { [math]::Round([double]$bytes / 1MB,4) }
}
$memory = [Collections.Generic.List[object]]::new()
function Add-Sample($role,$phase,$ws,$priv,$dedicated,$shared,$allocated,$cpu,$gc0,$gc1,$gc2) {
    $memory.Add([pscustomobject]@{
        round=$round;api=$api;mode=$mode;role=$role;phase=$phase
        ws=ConvertTo-MiB $ws;private=ConvertTo-MiB $priv;dedicated=ConvertTo-MiB $dedicated;shared=ConvertTo-MiB $shared
        allocated=ConvertTo-MiB $allocated;cpuMs=$cpu;gen0=$gc0;gen1=$gc1;gen2=$gc2
    })
}
# The paired Windows fixture now primes two masks per panel (dialogue
# and six buttons) plus ten runs of glyphs. Pin their dimensions, frame
# and RGBA byte count, so even one re-upload or a frame copy is visible.
# PanelCoverage now uses one guard texel per edge: 2 * (ceil(reach) + 1) + 1.
# The paired scene has reaches of 25 and 13 pixels. Keep exact sizes so
# the old two-texel guard or a second transfer cannot pass unnoticed.
$initial = @('53x53','53x53','80x30','165x44','138x43')
foreach ($caption in '52x17','72x19','44x15','91x19','84x19','54x15') {
    $initial += '29x29','29x29',$caption
}
$initial += '188x42'
$inputs = @{}
$frames = [Collections.Generic.List[object]]::new()
$sensor = [Collections.Generic.List[object]]::new()
$changes = [Collections.Generic.List[object]]::new()
$stages = [Collections.Generic.List[object]]::new()
$results = foreach ($item in $plan) {
    $round,$api,$mode = $item.Split(' ')
    $dir = "$Source/$round/$mode-$api"
    $run = $mode -eq 'run'
    $stats = [ordered]@{
        round=$round;api=$api;mode=$mode;publishMs=$null;visibleMs=$null;displayMs=$null
        draws=$null;changedHz=$null;p50=$null;p95=$null;p99=$null;max=$null;over16=$null;over33=$null
        observed=$null;changed=$null;missed=$null;renderCpuMs=$null;workerCpuMs=$null
        deviceMs=$null;setupMs=$null;compileMs=$null;gpu95=$null;submit95=$null;present95=$null
        uploadMiB=$null;readbackMiB=$null;rasterMs=$null;input=$scene.input
    }
    if ($api -eq 'wpf') {
        if (!(Test-Path "$dir/done")) { throw "Unfinished $item" }
        $stage = Read-Rows "$dir/export-*-stage.csv" 'w,h,px,py,dx,dy'
        if ($stage.w -ne '1280' -or $stage.h -ne '720' -or $stage.dx -ne '1.5' -or $stage.dy -ne '1.5' -or
            [math]::Abs([double]$stage.px-1920) -gt .01 -or [math]::Abs([double]$stage.py-1080) -gt .01) { throw "WPF stage $item" }
        $marks = @{}
        foreach ($row in Read-Rows "$dir/export-*-marks.csv" 'phase,at,worker') {
            $marks[$row.phase] = [long]$row.at
        }
        $trigger = $marks.shader
        $publications = @(Get-Content "$dir/publish.csv" | ForEach-Object { [long]$_ })
        $published = $publications[0]
        $events = @(Read-Rows "$dir/export-*-events.csv" 'phase,action,detail,count,bytes,ms')
        if (!($events | Where-Object { $_.action -eq 'gpu.texture.upload' -and $_.detail -eq 'opengl' }) -or
            !($events | Where-Object { $_.action -eq 'shader.frame.published' -and $_.detail -eq 'bitmap' })) { throw "WPF backend $item" }
        $stats.compileMs = [double]($events | Where-Object action -eq 'gpu.shader.compile').ms
        $ram = @(Read-Rows "$dir/export-*-memory.csv" 'phase,at,id,ws,priv,cpu,allocated,g0,g1,g2')
        $gpu = @(Read-Rows "$dir/export-*-gpu.csv" 'phase,id,dedicated,shared')
        $hostId = $ram[0].id
        if (@($ram.id | Sort-Object -Unique).Count -ne 2) { throw "Expected one worker $item" }
        foreach ($sample in $ram) {
            $role = if ($sample.id -eq $hostId) { 'client' } else { 'worker' }
            $g = $gpu | Where-Object { $_.phase -eq $sample.phase -and $_.id -eq $sample.id }
            Add-Sample $role $sample.phase $sample.ws $sample.priv $(if ($g) {$g.dedicated}) $(if ($g) {$g.shared}) $sample.allocated ([long]$sample.cpu/10000) $sample.g0 $sample.g1 $sample.g2
        }
        if ($run) {
            $idle = $marks.idleStart
            $idleEnd = $marks.idleEnd
            $start = $marks.motionStart
            $end = $marks.motionEnd
            if ($marks.idleEnd-$marks.idleStart -lt 99000000 -or $start-$published -lt 19500000) { throw "WPF timing $item" }
            $moving = @($publications | Where-Object { $_ -ge $start -and $_ -lt $end })
            $stats.draws = $moving.Count
            foreach ($at in $moving) {
                $frames.Add([pscustomobject]@{round=$round;api=$api;submit100ns=$at-$start;gpuMs=$null;recordMs=$null;presentMs=$null})
            }
            $during = @($events | Where-Object phase -eq 'motion')
            foreach ($event in $during) {
                $stages.Add([pscustomobject]@{round=$round;action=$event.action;count=$event.count;bytes=$event.bytes;ms=$event.ms})
            }
            $stats.uploadMiB = ConvertTo-MiB ($during | Where-Object action -eq 'gpu.texture.upload').bytes
            $stats.readbackMiB = ConvertTo-MiB ($during | Where-Object action -eq 'gpu.readback').bytes
            $stats.rasterMs = [double]($during | Where-Object action -eq 'shader.wpf.rasterize').ms / $stats.draws
        }
    } else {
        $log = Get-Content "$dir.txt" -Raw
        $e = Get-Content "$dir/events.json" -Raw | ConvertFrom-Json
        $inputHash = (Get-FileHash "$dir/input.json").Hash
        $glyphHash = (Get-FileHash "$dir/glyphs.json").Hash
        if (!$inputs.ContainsKey($mode)) { $inputs[$mode] = "$inputHash $glyphHash" }
        if ($inputs[$mode] -ne "$inputHash $glyphHash") { throw "Native input or glyphs changed $item" }
        $inputData = Get-Content "$dir/input.json" -Raw | ConvertFrom-Json
        if ($inputData.mode -ne $mode -or $inputData.hz -ne 120 -or $inputData.scale -ne 1.5 -or
            $inputData.viewport.DpiX -ne 1.5 -or $inputData.viewport.DpiY -ne 1.5 -or
            $inputData.viewport.Width -ne 1280 -or $inputData.viewport.Height -ne 720 -or
            $log -notmatch 'drawable=1920x1080 deviceUs=(\d+) setupUs=(\d+)') { throw "Native stage $item" }
        $stats.deviceMs = [long]$Matches[1]/1000
        $stats.setupMs = [long]$Matches[2]/1000
        $copies = @(Import-Csv "$dir/skia.csv")
        $copyApi = if ($api -eq 'vk') { 'vkCmdCopyBufferToImage' } else { 'glTexSubImage2D' }
        if ($copies.Count -ne $initial.Count) { throw "Incomplete or repeated Skia uploads $item" }
        for ($i=0; $i -lt $copies.Count; $i++) {
            $copy = $copies[$i]
            $expectedFrame = if ($i -eq $initial.Count-1) { 2 } else { 1 }
            if ($copy.api -ne $copyApi -or [int]$copy.frame -ne $expectedFrame -or
                "$($copy.width)x$($copy.height)" -ne $initial[$i] -or
                [int]$copy.knownBytes -ne 4 * [int]$copy.width * [int]$copy.height) {
                throw "Unexpected Skia upload $item at index $i"
            }
        }
        if ($log -notmatch 'validation=False displayWhite=3' -or
            $log -notmatch "skiaCopies=$($copies.Count) hostReadbacks=0 " -or $log -notmatch 'slots=2 ' -or
            $log -notmatch 'desktop=3840x2160 refresh=120 ' -or
            $log -notmatch 'readback=False' -or
            $log -notmatch 'NVIDIA GeForce RTX 5070 Ti' -or $e.reads -ne 3 -or $e.Uploads -ne 2 -or
            ($api -eq 'vk' -and $log -notmatch 'FIFO images=') -or
            ($api -eq 'gl' -and $log -notmatch 'swapInterval=1')) { throw "Output path $item" }
        $trigger = $e.trigger
        $published = $e.published
        $ticks = @(Import-Csv "$dir/ticks.csv")
        if ($ticks[-1].phase -ne 'clear' -or $ticks[-1].frame -ne [string]$ticks.Count -or
            $log -notmatch "Cmotion reads=3 frames=$($ticks.Count) ") { throw "Incomplete frame log $item" }
        foreach ($sample in $e.memory) {
            $phase = switch ($sample.point) { 'dialogue' {'line'} 'motion' {'motionStart'} 'end' {if ($run) {'motionEnd'} else {'end'}} default {$sample.point} }
            Add-Sample client $phase $sample.ws $sample.priv $sample.dedicated $sample.shared $sample.allocated $sample.cpuMs $sample.gen0 $sample.gen1 $sample.gen2
        }
        foreach ($phase in 'before','closed') {
            $sample = Get-Content "$dir/$phase.json" -Raw | ConvertFrom-Json
            Add-Sample client $phase $sample.ws $sample.priv $sample.dedicated $sample.sharedBytes $sample.allocated $sample.cpuMs $null $null $null
        }
        if ($run) {
            $idle = $e.idle
            $idleEnd = $trigger
            $start = $e.start
            $end = $e.end
            if ($trigger-$e.idle -lt 100000000 -or $start-$e.warm -ne 20000000) { throw "Native timing $item" }
            $moving = @($ticks | Where-Object phase -eq 'motion')
            $stats.draws = $moving.Count
            $stats.missed = $e.Missed
            # Keep source times relative to the observation window. A late
            # submit can cross its upper bound when drawing began just before it.
            foreach ($frame in $moving) {
                $frames.Add([pscustomobject]@{
                    round=$round;api=$api;submit100ns=[long]$frame.submitted100ns-$start
                    gpuMs=$frame.gpu;recordMs=$frame.recordSubmit;presentMs=$frame.present
                })
            }
            foreach ($key in 'gpu','recordSubmit','present') {
                $field = if ($key -eq 'recordSubmit') { 'submit95' } else { $key+'95' }
                $stats[$field] = Get-Percentile @($moving | ForEach-Object { [double]$_.$key }) .95
            }
            if ($copies | Where-Object { [int]$_.frame -ge [int]$moving[0].frame }) { throw "Unexpected Skia copies $item" }
            $stats.uploadMiB = 0
            $stats.readbackMiB = 0
        }
    }
    # Accept a visible change only after publication with a pre-command sample.
    # Work in WGC/QPC units of 100 ns. Subtract the origin before archiving.
    $observed = @(Import-Csv "$dir/display.csv")
    if ($published -lt $trigger -or !$observed.Count -or [long]$observed[0].time100ns -ge $trigger) { throw "No baseline $item" }
    $previous = 0L
    $before = $null
    $visible = 0L
    $times = [Collections.Generic.List[long]]::new()
    $repeats = [Collections.Generic.List[long]]::new()
    $samples = $still = $idleSamples = 0
    $lastHash = $null
    foreach ($row in $observed) {
        $at = [long]$row.time100ns
        if ($at -le $previous) { throw "Non-monotone display time $item" }
        if ($at -lt $trigger) { $before = $row.hash }
        if (!$visible -and $at -ge $published -and $row.hash -ne $before) { $visible = $at }
        if ($run -and $at -ge $idle -and $at -lt $idleEnd) {
            $idleSamples++
            if ($null -ne $lastHash -and $row.hash -ne $lastHash) { $still++ }
        }
        if ($run -and $at -ge $start -and $at -lt $end) {
            $samples++
            if ($row.hash -ne $lastHash) { $times.Add($at) } else { $repeats.Add($at-$start) }
        }
        $lastHash = $row.hash
        $previous = $at
    }
    if (!$visible -or ($run -and $visible -ge $start)) { throw "No effect transition $item" }
    $stats.publishMs = ($published-$trigger)/10000
    $stats.visibleMs = ($visible-$trigger)/10000
    $stats.displayMs = ($visible-$published)/10000
    if ($run) {
        if ($times.Count -lt 2 -or $end-$start -lt 99000000 -or $end-$start -gt 110000000 -or
            $times[0]-$start -gt 5000000 -or $end-$times[-1] -gt 5000000) { throw "Missing or short motion $item" }
        # A 4 Hz scanline has a period of 250 ms. Count repeated hashes
        # one period apart (within a 60 Hz tick), separately from lost samples.
        $near = 0
        for ($i=1; $i -lt $repeats.Count; $i++) {
            if ([math]::Abs($repeats[$i]-$repeats[$i-1]-2500000) -le 166667) { $near++ }
        }
        $submits = @($frames | Where-Object { $_.round -eq $round -and $_.api -eq $api } | ForEach-Object { $_.submit100ns })
        if ($submits.Count -ne $stats.draws) { throw "Publication count $item" }
        $intervals = @(for ($i=1; $i -lt $submits.Count; $i++) { ($submits[$i]-$submits[$i-1])/10000 })
        $sensor.Add([pscustomobject]@{
            round=$round;api=$api;idleObserved=$idleSamples;idleChanges=$still
            publicationP95=Get-Percentile $intervals .95
            duplicates=$repeats.Count;near250ms=$near;repeated100ns=$repeats -join ' '
        })
        $stats.observed = $samples
        $stats.changed = $times.Count
        $stats.changedHz = $times.Count * 1e7 / ($end-$start)
        $dt = @(for ($i=1; $i -lt $times.Count; $i++) { ($times[$i]-$times[$i-1])/10000 })
        $stats.p50 = Get-Percentile $dt .50
        $stats.p95 = Get-Percentile $dt .95
        $stats.p99 = Get-Percentile $dt .99
        $stats.max = Get-Percentile $dt 1
        $stats.over16 = 100 * @($dt | Where-Object { $_ -gt 16.67 }).Count / $dt.Count
        $stats.over33 = 100 * @($dt | Where-Object { $_ -gt 33.33 }).Count / $dt.Count
        $changes.Add([pscustomobject]@{
            round=$round;api=$api;duration=$end-$start
            changes=($times | ForEach-Object { $_-$start }) -join ' '
        })
        foreach ($role in $(if ($api -eq 'wpf') { 'client','worker' } else { 'client' })) {
            $series = @($memory | Where-Object { $_.round -eq $round -and $_.api -eq $api -and $_.mode -eq 'run' -and $_.role -eq $role })
            $cpu = ($series | Where-Object phase -eq 'motionEnd').cpuMs - ($series | Where-Object phase -eq 'motionStart').cpuMs
            if ($role -eq 'worker') { $stats.workerCpuMs = $cpu } else { $stats.renderCpuMs = $cpu }
        }
    }
    [pscustomobject]$stats
}

# One observation per launch. Do not combine intervals across machines,
# APIs, or rounds. The historical span comes from WPF compared to itself.
$aa = Import-Csv "$base/motion/aa.tsv" -Delimiter "`t"
$metrics = @{ visibleMs='shader_visible';publishMs='shader_publish';changedHz='visible_fps'
    p50='visible_p50';p95='visible_p95';p99='visible_p99';max='visible_max';over16='visible_over_16.67';over33='visible_over_33.33' }
$pairs = foreach ($route in 'wpf-vk','wpf-gl','vk-gl') {
    $left,$right = $route.Split('-')
    foreach ($mode in 'first','run') {
        $cache = if ($mode -eq 'first') { 'first' } else { 'repeat' }
        foreach ($metric in ($metrics.Keys | Sort-Object)) {
            if ($mode -eq 'first' -and $metric -notin 'visibleMs','publishMs') { continue }
            $a = @($results | Where-Object { $_.mode -eq $mode -and $_.api -eq $left } | ForEach-Object { $_.$metric })
            $b = @($results | Where-Object { $_.mode -eq $mode -and $_.api -eq $right } | ForEach-Object { $_.$metric })
            $delta = @(foreach ($i in 0..4) { $b[$i]-$a[$i] })
            $span = [double]($aa | Where-Object { $_.cache -eq $cache -and $_.metric -eq $metrics[$metric] }).spanAA
            [pscustomobject]@{
                pair=$route;mode=$mode;metric=$metric;left=Get-Median $a;right=Get-Median $b
                delta=Get-Median $delta;spanWpfAA=$span;higher=@($delta | Where-Object { $_ -gt 0 }).Count
                lower=@($delta | Where-Object { $_ -lt 0 }).Count
            }
        }
    }
}
if (Test-Path -LiteralPath $Output) { throw 'Choose a new report directory' }
[void](New-Item -ItemType Directory -Path $Output)
$results | Export-Csv "$Output/runs.csv"
$sensor | Export-Csv "$Output/sensor.csv"
$frames | Export-Csv "$Output/frames.csv"
$changes | Export-Csv "$Output/changes.csv"
$memory | Export-Csv "$Output/memory.csv"
$stages | Export-Csv "$Output/wpf.csv"
$pairs | Export-Csv "$Output/pairs.csv"
$plan | Set-Content "$Output/order.txt"
$inputs | ConvertTo-Json | Set-Content "$Output/inputs.json"
Copy-Item "$Source/machine.json" $Output

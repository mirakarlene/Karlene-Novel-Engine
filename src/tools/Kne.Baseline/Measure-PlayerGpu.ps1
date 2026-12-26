# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Source,[Parameter(Mandatory)][string]$Output,
    [switch]$Archive,[switch]$Replay,[switch]$Startup,[switch]$ClientOnly)
$ErrorActionPreference='Stop'
if ($ClientOnly -and !$Startup) { throw 'Client timing only applies to startup diagnostics' }
Set-StrictMode -Version Latest
[Threading.Thread]::CurrentThread.CurrentCulture=[cultureinfo]::InvariantCulture
$dest=(New-Item $Output -ItemType Directory).FullName
if ($Replay) {
    if ($Archive -or (Get-FileHash "$Source/raw.zip").Hash -ne (Get-Content "$Source/raw.sha256" -Raw).Trim()) {
        throw 'Invalid replay options or digest'
    }
    Expand-Archive -LiteralPath "$Source/raw.zip" -DestinationPath "$dest/raw"
    $Source="$dest/raw"
}
function Get-Quantile([double[]]$Values, [double]$P=.5) {
    if (!$Values.Count) { throw 'Empty distribution' }
    [array]::Sort($Values)
    $n=$Values.Count
    if ($P -eq .5 -and $n%2 -eq 0) { return ($Values[$n/2-1]+$Values[$n/2])/2 }
    return $Values[[math]::Ceiling($P*$n)-1]
}
$groups=[Collections.Generic.List[object]]::new()
$cases=@(Get-ChildItem $Source -Directory | Where-Object Name -Match '^[1-6]-(control|separate|batch|preload)$')
$variants=if ($Startup) { 'control','preload' } else { 'control','separate','batch' }
if (!$cases.Count -or $cases.Count%$variants.Count) { throw 'Incomplete series' }
$names=@()
if (!$Startup) { $names+='reference' }
foreach ($i in 1..($cases.Count/$variants.Count)) { foreach ($variant in $variants) { $names+="$i-$variant" } }
$startupRows=[Collections.Generic.List[object]]::new()
$runs=foreach ($name in $names) {
    $dir="$Source/$name/vk"
    $data=Get-Content "$dir/budget.json" -Raw -Encoding UTF8|ConvertFrom-Json
    $session=Get-Content "$dir/transport.json" -Raw|ConvertFrom-Json
    $profile=!$Startup -and $name -notmatch 'control'
    $batch=$name -match 'batch'
    $bytes=if ($name -eq 'reference') { 176 } else { 15990784 }
    $expected=if ($batch) { 1 } else { 3 }
    if (!$session.clientExited -or !$session.workerExited -or $session.workerCount -ne 1 -or
        $session.commands -ne 10 -or !$data.Balanced -or !$data.live -or !$data.lidara -or
        $data.commands.Count -ne 10 -or $data.mode -ne 'vk' -or $data.checks -ne 1 -or
        $data.Uploads -ne 3 -or $data.stats.UploadedBytes -ne $bytes -or $data.UploadSubmissions -ne $expected -or
        $data.batch -ne $batch -or $data.profile -ne $profile -or $data.frequency -le 0 -or
        $data.end-$data.start -ne 10000000*$data.seconds) { throw "Invalid route $name" }
    $motion=@($data.raw.Where({$_.Phase -eq 'motion'}))
    if ($motion.Count -ne $data.motionHits -or $motion.Count -lt $data.seconds*10 -or
        $motion[0].begin -lt 0 -or $motion[0].begin -gt 5000000 -or
        $motion[-1].returned -lt ($data.end-$data.start-5000000)) { throw "Stalled or uncached $name" }
    for ($j=0; $j -lt $data.raw.Count; $j++) {
        $f=$data.raw[$j]
        if ($f.gpu -lt 0 -or $f.sent -lt $f.begin -or $f.returned -lt $f.sent -or
            ($j -and ($f.Frame -ne 1+$data.raw[$j-1].Frame -or $f.begin -lt $data.raw[$j-1].returned))) {
            throw "Invalid frame stream $name"
        }
    }
    $uploadGpu=$null
    if ($profile) {
        $p=Get-Content "$dir/passes.json" -Raw|ConvertFrom-Json
        if ($p.detail.Count -ne $data.raw.Count -or $p.uploads.Count -ne $expected -or
            ($p.uploads|Measure-Object Bytes -Sum).Sum -ne $bytes) { throw "Missing queries $name" }
        $uploadGpu=($p.uploads|Measure-Object Ms -Sum).Sum
        for ($j=0; $j -lt $p.detail.Count; $j++) {
            $d=$p.detail[$j]
            $f=$data.raw[$j]
            $s=$d.stages
            if ($d.Frame -ne $f.Frame -or $d.Phase -ne $f.Phase -or $d.gpu -ne $f.gpu -or
                $s.Final -lt 0 -or $s.Native -lt 0 -or $s.Skia -lt 0 -or $s.Shader -lt 0 -or
                $s.Native+$s.Skia+$s.Shader+$s.Final -gt $d.gpu+.000001 -or
                ($f.Phase -eq 'motion' -and (!$s.ShaderPasses -or !$s.SkiaPasses))) {
                throw "Invalid GPU markers $name frame $($f.Frame)"
            }
        }
        foreach ($phase in 'step1','move','step6','motion','step9','wipe') {
            $items=@($p.detail.Where({$_.Phase -eq $phase}))
            if (!$items.Count) { throw "Missing phase $name $phase" }
            $stages=@($items|ForEach-Object {$_.stages})
            $groups.Add([pscustomobject]@{
                run=$name; phase=$phase; frames=$items.Count; gpu=Get-Quantile $items.gpu
                native=Get-Quantile $stages.Native; skia=Get-Quantile $stages.Skia
                shader=Get-Quantile $stages.Shader; final=Get-Quantile $stages.Final
                barriers=Get-Quantile $stages.Barriers; skiaBarriers=Get-Quantile $stages.SkiaBarriers
                skiaSubmits=Get-Quantile $stages.Submits; copies=($stages|Measure-Object Copies -Sum).Sum
            })
        }
    }
    # PresentMon observes DXGI events, not Vulkan frame IDs. Keep all
    # display tails in the same time range, even when flags change.
    $pm=@(Import-Csv "$dir/present.csv")
    $scale=10000000.0/$data.frequency
    if (!$pm.Count -or (!$ClientOnly -and ([long]$pm[0].QPCTime*$scale -gt $data.start -or
        [long]$pm[-1].QPCTime*$scale -lt $data.end))) { throw "Partial ETW capture $name" }
    $previous=''
    $last=0L
    $dropped=$changes=0
    $display=foreach ($event in $pm) {
        $at=[long]$event.QPCTime
        if ($at -le $last -or $event.ProcessID -ne $pm[0].ProcessID -or
            $event.SwapChainAddress -ne $pm[0].SwapChainAddress) { throw "Mixed presentation stream $name" }
        $last=$at
        $flags="$($event.PresentMode)/$($event.SyncInterval)/$($event.AllowsTearing)"
        if ($at*$scale -ge $data.start -and $at*$scale -lt $data.end) {
            if ($previous -and $flags -ne $previous) { $changes++ }
            if ($event.Dropped -eq '1') { $dropped++ }
            elseif ($event.Dropped -eq '0' -and [double]$event.msBetweenDisplayChange -gt 0) {
                [double]$event.msBetweenDisplayChange
            } else { throw "Invalid ETW event $name" }
        }
        $previous=$flags
    }
    if (!$ClientOnly -and @($display).Count -lt $data.seconds*10) { throw "Insufficient display coverage $name" }
    $first=$data.raw.Where({$_.Phase -eq 'step6'})[0]
    if ($Startup) {
        $preload=$name -match 'preload'
        if ((!$ClientOnly -and $data.inactive.Count) -or $preload -ne ($data.hint -eq 'game/lines.kneshader') -or $preload -ne ($data.hintTicks -gt 0) -or
            $data.skSL -le 0 -or $data.ganesh -le 0 -or $data.clientReady -lt $data.open -or
            $null -eq $data.adapter -or ($startupRows.Count -and $data.adapter -ne $startupRows[0].adapter)) {
            throw "Invalid first effect $name"
        }
        $intervals=for ($j=1; $j -lt $motion.Count; $j++) { ($motion[$j].sent-$motion[$j-1].sent)/10000.0 }
        $memory=Get-Content "$dir/step6.json" -Raw|ConvertFrom-Json
        $startupRows.Add([pscustomobject]@{
            run=$name; adapter=$data.adapter; readyMs=$data.clientReady/10000; firstSceneMs=$data.commands[0].sinceStart/10000
            prepareMs=$data.hintTicks/10000; tailMs=$data.tail/10000; skSL=$data.skSL; ganesh=$data.ganesh
            totalMs=$data.commands[5].sinceStart/10000; sent95=Get-Quantile $intervals .95
            ws=$memory.ws; private=$memory.priv; dedicated=$memory.dedicated; shared=$memory.sharedBytes
        })
    }
    $result=[pscustomobject]@{
        run=$name; bytes=$bytes; uploads=$expected; uploadMs=$data.uploadMs; waitMs=$data.uploadWaitMs
        transferMs=$uploadGpu; openMs=$data.open/10000; graphMs=$data.commands[5].graph/10000
        firstMs=$data.commands[5].paint/10000; firstGpuMs=$first.gpu; recordMs=$first.record
        frames=$motion.Count; gpuMs=Get-Quantile $motion.gpu; gpu95=Get-Quantile $motion.gpu .95
        fence95=Get-Quantile $motion.wait .95; acquire95=Get-Quantile $motion.acquire .95
        shown=$(if (!$ClientOnly) { $display.Count }); dropped=$dropped
        display95=$(if (!$ClientOnly) { Get-Quantile $display .95 }); maxMs=$(if (!$ClientOnly) { Get-Quantile $display 1 })
        inactive=$data.inactive.Count; flagChanges=$changes
    }
    # A background window can stop producing displayed frames. Never
    # substitute driver submissions or incomplete ETW counts for display.
    if ($ClientOnly) { $result | Select-Object -Property * -ExcludeProperty shown,dropped,display95,maxMs,flagChanges }
    else { $result }
    if ($Archive) {
        $out=(New-Item "$dest/raw/$name/vk" -ItemType Directory -Force).FullName
        Copy-Item "$dir/budget.json","$dir/transport.json" $out
        if ($Startup) { Copy-Item "$dir/step6.json" $out }
        if ($profile) { Copy-Item "$dir/passes.json" $out }
        foreach ($event in $pm) { $event.ProcessID='1'; $event.SwapChainAddress='1' }
        $pm | Select-Object ProcessID,SwapChainAddress,QPCTime,PresentMode,SyncInterval,AllowsTearing,Dropped,
            msBetweenDisplayChange | Export-Csv "$out/present.csv" -NoTypeInformation
    }
}
$runs|Export-Csv "$dest/runs.csv" -NoTypeInformation
if ($Startup) { $startupRows|Export-Csv "$dest/startup.csv" -NoTypeInformation }
else { $groups|Export-Csv "$dest/passes.csv" -NoTypeInformation }
if ($Archive) {
    Compress-Archive "$dest/raw/*" "$dest/raw.zip"
    (Get-FileHash "$dest/raw.zip").Hash|Set-Content "$dest/raw.sha256" -Encoding ASCII
}

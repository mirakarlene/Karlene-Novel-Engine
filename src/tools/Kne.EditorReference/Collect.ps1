# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Root,[Parameter(Mandatory)][string]$Output)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$dir=(New-Item -ItemType Directory -Path $Output).FullName
# Keep the raw time series, but exclude project copies, ETW traces, process
# identities, machine paths and absolute timestamps from the reference.
function Save-Rows($name,[string[]]$rows){
    if($rows.Count -lt 2){throw "Missing $name"}
    $path="$dir/$name.csv"
    if($rows.Count -lt 2000){
        [IO.File]::WriteAllText($path,($rows -join "`n")+"`n")
    }else{
        $file=[IO.File]::Create("$path.gz")
        try{
            $zip=[IO.Compression.GZipStream]::new($file,[IO.Compression.CompressionLevel]::Optimal)
            try{$zip.Write([Text.Encoding]::UTF8.GetBytes(($rows -join "`n")+"`n"))}
            finally{$zip.Dispose()}
        }finally{$file.Dispose()}
    }
}
function Require-Pass($path){
    $trx=[xml](Get-Content "$path/run.trx" -Raw)
    if($trx.TestRun.Results.UnitTestResult.outcome -ne 'Passed'){throw $path}
}
function Combine($name,$source,$trials,$prefix='width,trial'){
    $header=$null
    $rows=foreach($trial in $trials){
        $path="$Root/$source/$trial"
        Require-Pass $path
        $data=Get-Content "$path/$name.csv"
        if($name -eq 'costs'){
            $data=foreach($line in $data){$line.Substring(0,$line.LastIndexOf(',', $line.LastIndexOf(',')-1))}
        }
        if(!$header){$header=$data[0];"$prefix,$header"}
        if($data[0] -ne $header){throw $trial}
        $key=$trial.Replace('/',',')
        foreach($row in $data[1..($data.Count-1)]){"$key,$row"}
    }
    Save-Rows $name $rows
}
$trials=foreach($w in 1500,1100){foreach($n in 1..5){"$w/$n-a";"$w/$n-b"}}
$sessions=@('width,trial,height,clientWidth,clientHeight,dpi,testhostUs,tier')
$routes=@('width,trial,step,route,command,us,cpuUs,uiBytes,processBytes,g0,g1,g2,layout')
foreach($trial in $trials){
    $path="$Root/pairs/$trial"
    Require-Pass $path
    $key=$trial.Replace('/',',')
    $s=(Get-Content "$path/session.txt").Split(',')
    $elapsed=[math]::Floor(([datetimeoffset]::Parse($s[8])-[datetimeoffset]::Parse($s[7])).Ticks / 10)
    $sessions+="$key,$($s[2..5] -join ','),$elapsed,$($s[9])"
    $routes+=foreach($row in (Get-Content "$path/costs.csv"|Select-Object -Skip 1)){
        "$key,$($row.Split(',')[0..10] -join ',')"
    }
}
Save-Rows sessions $sessions
Save-Rows routes $routes
# Keep the aborted development run separate. A reproduction with the
# corrected selection does not need to recreate this fixture error.
if(Test-Path "$Root/pilot/costs.csv"){
    $pilot=foreach($line in (Get-Content "$Root/pilot/costs.csv")){$line.Split(',')[0..10] -join ','}
    Save-Rows pilot $pilot
}
Combine short short $trials
Combine history short $trials
foreach($name in 'lifetime','scale','drain'){Combine $name $name '1500/single','1100/single'}
foreach($name in 'graph','sections','costs'){Combine $name 'profile/profile/1500' 'trace','direct','batch' 'trial'}
Combine undo 'profile/profile/1500' 'direct','batch' 'trial'
# Sampled thread time includes waits. Restrict it to the dispatcher whose
# stack actually enters RenderCanvasLinks. Never add nested inclusive totals.
$trace=Get-Content "$Root/profile/profile/1500/trace/open.speedscope.json" -Raw | ConvertFrom-Json -AsHashtable
$names=[string[]]$trace.shared.frames.name
$frame=[array]::IndexOf($names,'KNE!KNE.ScriptEditor.RenderCanvasLinks()')
$ui=@($trace.profiles.Where({$_.events.frame -contains $frame}))
if($frame -lt 0 -or $ui.Count -ne 1 -or $ui[0].unit -ne 'milliseconds'){throw 'Missing UI profile'}
$times=@{}
$stack=[Collections.Generic.Stack[double]]::new()
foreach($event in $ui[0].events){
    if($event.type -eq 'O'){$stack.Push($event.at);continue}
    $elapsed=$event.at-$stack.Pop()
    $method=$names[$event.frame]
    if($method -match '\.(RenderCanvasLinks|OnMeasuredSizeChange|PositionResizeHandles|PortAnchor|RemoveVisualChild|AddVisualChild|OnVisualChildrenChanged)\('){
        $times[$Matches[1]]+=$elapsed
    }
}
if($stack.Count){throw 'Unclosed trace frames'}
$summary=@('section,sampledUs',"thread,$([long](1000*($ui[0].endValue-$ui[0].startValue)))")
foreach($key in ($times.Keys|Sort-Object)){$summary+="$key,$([long](1000*$times[$key]))"}
Save-Rows sampled $summary
Combine idle . 'motion/1500/capture','motion/1500/plain','desktop/1500/capture','desktop/1500/plain' 'profile,width,trial'
# Express timestamps in microseconds relative to the measured interval.
# Retain adjacent callbacks and presentations independently, including drops.
$ticks=[Collections.Generic.List[string]]::new()
$ticks.Add('trial,seconds,us,frame,changeUs,queueUs,g0,g1,g2,active,visible')
$display=[Collections.Generic.List[string]]::new()
$display.Add('seconds,chain,us,dropped,mode,apiMs,readyMs,displayMs,gpuActiveMs')
$loads=@('trial,seconds,width,height,clientWidth,clientHeight,dpi,tier,cpuUs,gpuUs')
foreach($profile in 'motion','desktop'){
foreach($side in 'capture','plain'){
    $rootDir="$Root/$profile/1500/$side"
    $trial="$profile-$side"
    $s=(Get-Content "$rootDir/motion.txt").Split(',')
    foreach($seconds in 10,90){
        $path="$rootDir/$seconds"
        $range=Import-Csv "$path/range.csv"
        $begin=[long]$range.begin
        $factor=1e6/[long]$range.frequency
        if(([long]$range.end-$begin)*$factor -ne $seconds*1e6){throw $path}
        $loads+="$trial,$seconds,$($s[0..4] -join ','),$($s[6]),$((Get-Content "$path/load.csv")[1])"
        foreach($r in (Import-Csv "$path/ticks.csv")){
            $us=[long](([long]$r.qpc-$begin)*$factor)
            $change=if($r.changed -ne '0'){[long](([long]$r.changed-$begin)*$factor)}
            $queue=[long]([long]$r.queue*$factor)
            $ticks.Add("$trial,$seconds,$us,$($r.frame),$change,$queue,$($r.g0),$($r.g1),$($r.g2),$($r.active),$($r.visible)")
        }
        if($side -eq 'plain' -or $profile -eq 'motion'){continue}
        $chains=@{}
        foreach($r in (Import-Csv "$path/present.csv")){
            $us=[long](([long]$r.QPCTime-$begin)*$factor)
            if($us -lt 0 -or $us -ge $seconds*1e6){continue}
            if(!$chains.ContainsKey($r.SwapChainAddress)){$chains[$r.SwapChainAddress]=$chains.Count}
            $display.Add("$seconds,$($chains[$r.SwapChainAddress]),$us,$($r.Dropped),$($r.PresentMode),$($r.msInPresentAPI),$($r.msUntilRenderComplete),$($r.msUntilDisplayed),$($r.msGPUActive)")
        }
    }
}}
Save-Rows load $loads
Save-Rows ticks $ticks
Save-Rows display $display
$hashes=foreach($file in (Get-ChildItem -LiteralPath $dir -File | Sort-Object Name)){
    "$($file.Name)`t$((Get-FileHash $file.FullName).Hash)"
}
[IO.File]::WriteAllText("$dir/sha256.tsv",($hashes -join "`n")+"`n")

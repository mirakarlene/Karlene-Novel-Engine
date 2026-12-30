# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Before,[Parameter(Mandatory)][string]$After,
      [Parameter(Mandatory)][string]$Output,[Parameter(Mandatory)][string]$PresentMon,
      [ValidateRange(1,10)][int]$Pairs=5,[ValidateSet(10,90)][int]$Seconds=10,
      [ValidateSet(1100,1500)][int]$Width=1500,[switch]$Summarize)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
[Threading.Thread]::CurrentThread.CurrentCulture=[Globalization.CultureInfo]::InvariantCulture
$fixtures=(Resolve-Path "$PSScriptRoot/../../KNE.Tests/Compatibility/Fixtures").Path
$frequency=[Diagnostics.Stopwatch]::Frequency
function Quantile([double[]]$data,[double]$q){
    if(!$data.Count){return $null}
    [array]::Sort($data)
    [Math]::Round($data[[int][Math]::Ceiling($q*$data.Count)-1],4)
}
function Read-Trial($folder,$api,$variant,$pair){
    $path=@(Get-ChildItem -LiteralPath $folder -Directory -Filter "$api-*")
    if($path.Count -ne 1){throw "Missing or ambiguous $folder"}
    $report=$path[0].FullName
    $info=Get-Content "$report/summary.json" -Raw|ConvertFrom-Json
    $frames=@(Import-Csv "$report/frames.csv")
    if(!$info.visible -or $info.frequency -ne $frequency -or $info.count -ne $frames.Count -or
       $info.api -ne $api -or $info.width -ne $Width -or $info.FrameRate -ne 60 -or !$info.VSync){throw "Configuration $folder"}
    $present=@(Import-Csv "$folder/present.csv"|Where-Object {
        [int]$_.ProcessID -eq $info.Id -and [long]$_.QPCTime -ge $info.start -and
        [long]$_.QPCTime -le [long]$frames[-1].submitted+$frequency*.006
    })
    # The driver may present on another thread just after Draw returns.
    # Require the nearest submission within 6 ms (less than half a 60 Hz
    # period), never reusing a frame after a missing or dropped event.
    $index=0
    $time=[Collections.Generic.List[double]]::new()
    $latency=[Collections.Generic.List[double]]::new()
    $matched=[Collections.Generic.HashSet[int]]::new()
    $untilPresent=[Collections.Generic.List[double]]::new()
    foreach($row in $present){
        $qpc=[long]$row.QPCTime
        while($index+1 -lt $frames.Count -and
            $qpc -gt ([long]$frames[$index].submitted+[long]$frames[$index+1].submitted)*.5){$index++}
        if([long]$frames[$index].ready -gt $qpc -or
           [Math]::Abs($qpc-[long]$frames[$index].submitted) -gt $frequency*.006 -or !$matched.Add($index)){
            throw "Ambiguous Present at $qpc in $folder"
        }
        $untilPresent.Add(($qpc-[long]$frames[$index].ready)*1000.0/$frequency)
        if([int]$row.Dropped -eq 0 -and [double]$row.msUntilDisplayed -gt 0){
            $time.Add(($qpc-$info.start)*1000.0/$frequency+[double]$row.msUntilDisplayed)
            $latency.Add(($qpc-[long]$frames[$index].input)*1000.0/$frequency+[double]$row.msUntilDisplayed)
        }
    }
    if($time.Count -lt 2 -or $matched.Count -ne $frames.Count -or
       @($present.SwapChainAddress|Sort-Object -Unique).Count -ne 1){throw "Incomplete PresentMon data $folder"}
    $intervals=@(for($i=1;$i -lt $time.Count;$i++){ $time[$i]-$time[$i-1] })
    if(($intervals|Measure-Object -Minimum).Minimum -le 0){throw "Display ordering $folder"}
    $cpu=@($frames|ForEach-Object {([long]$_.ready-[long]$_.input)*1000.0/$frequency})
    $warm=$info.warm
    $end=$info.end
    [pscustomobject]@{
        api=$api;variant=$variant;pair=$pair;width=$Width;seconds=$Seconds
        submitted=$frames.Count;matched=$matched.Count;shown=$time.Count;dropped=$matched.Count-$time.Count
        fps=[Math]::Round(1000*($time.Count-1)/($time[-1]-$time[0]),3)
        p95=Quantile $intervals .95;p99=Quantile $intervals .99
        over20=@($intervals.Where({$_ -gt 20})).Count
        inputP95=Quantile $latency .95;dispatchP95=Quantile $cpu .95
        # The wait for the frame limiter is included here. GPU work and
        # display latency may overlap and must not be added as independent costs.
        untilPresentP95=Quantile $untilPresent .95
        renderP95=Quantile $present.msUntilRenderComplete .95
        updates=[Math]::Round(($frames|Measure-Object updates -Average).Average,3)
        gpuP95=Quantile $present.msGPUActive .95;presentP95=Quantile $present.msUntilDisplayed .95
        bytes=[Math]::Round(($frames|Measure-Object allocated -Average).Average)
        gen0=($frames|Measure-Object collections -Sum).Sum
        pauseMs=($frames|Measure-Object pauseTicks -Sum).Sum/10000
        startMs=($info.opened-[long](Get-Content "$folder/launch.txt"))*1000.0/$frequency
        graphMs=($info.loaded-$info.opened)*1000.0/$frequency
        private=$end.PrivateMemorySize64;working=$end.WorkingSet64;dedicated=$end.dedicated;shared=$end.shared
        handles=$end.HandleCount;deltaHandles=$end.HandleCount-$warm.HandleCount
    }
}
function Start-Trial($exe,$folder,$api){
    $app=[Diagnostics.ProcessStartInfo]::new((Resolve-Path $exe).Path)
    $app.UseShellExecute=$false
    $app.CreateNoWindow=$true
    $app.RedirectStandardError=$true
    foreach($arg in $api,$folder,$fixtures,'--motion',"$Width","$Seconds"){$app.ArgumentList.Add($arg)}
    $stamp=[Diagnostics.Stopwatch]::GetTimestamp()
    $p=[Diagnostics.Process]::Start($app)
    $monitor=$null
    try{
        $errors=$p.StandardError.ReadToEndAsync()
        $capture=[Diagnostics.ProcessStartInfo]::new($PresentMon)
        $capture.UseShellExecute=$false
        $capture.CreateNoWindow=$true
        $capture.RedirectStandardError=$true
        foreach($arg in '--process_id',"$($p.Id)",'--session_name',"KNE-D-$($p.Id)",
            '--timed',"$($Seconds+5)",'--terminate_after_timed','--no_console_stats',
            '--no_track_input','--v1_metrics','--qpc_time','--output_file',"$folder/present.csv"){
            $capture.ArgumentList.Add($arg)
        }
        $monitor=[Diagnostics.Process]::Start($capture)
        $monitorErrors=$monitor.StandardError.ReadToEndAsync()
        Set-Content "$folder/launch.txt" $stamp
        if(!$p.WaitForExit(($Seconds+15)*1000)){throw "Editor timeout $folder"}
        if(!$monitor.WaitForExit(9000)){throw 'PresentMon timeout'}
        if($p.ExitCode){throw $errors.Result}
        if($monitor.ExitCode){throw $monitorErrors.Result}
    }finally{
        foreach($child in $p,$monitor){
            if($child){
                if(!$child.HasExited){$child.Kill($true);$child.WaitForExit()}
                $child.Dispose()
            }
        }
    }
}
if(!$Summarize){
    if((Get-FileHash $PresentMon).Hash -ne '809c339627136cb618b1c702a330045614d90bed42a9a4c74f0d817d8142845a'){throw 'Expected PresentMon 2.6.1 x64'}
    $PresentMon=(Resolve-Path $PresentMon).Path
    $Output=(New-Item $Output -ItemType Directory).FullName
}
$failed=0
$results=foreach($pair in 1..$Pairs){
    foreach($api in 'Vulkan','OpenGL'){
        $order=if($pair%2){'base','candidate'}else{'candidate','base'}
        foreach($variant in $order){
            $folder=Join-Path $Output "$api-$pair-$variant"
            if(!$Summarize){
                $exe=if($variant -eq 'base'){$Before}else{$After}
                $null=New-Item $folder -ItemType Directory
                Start-Trial $exe $folder $api
            }
            try{Read-Trial $folder $api $variant $pair}
            catch{Write-Warning $_; $failed++}
        }
    }
}
$results|Export-Csv "$Output/runs.csv" -NoTypeInformation
$results|Format-Table api,variant,pair,fps,p95,p99,inputP95,bytes
if($failed){throw "$failed incomplete traces"}

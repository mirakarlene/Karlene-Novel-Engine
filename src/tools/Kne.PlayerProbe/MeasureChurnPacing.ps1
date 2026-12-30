# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output,[string]$Player,[string]$PresentMon,
      [ValidateRange(1,10)][int]$Pairs=5,[switch]$AnalyzeOnly)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
[Threading.Thread]::CurrentThread.CurrentCulture=[Globalization.CultureInfo]::InvariantCulture

function Measure-PairMember($mode,$dir) {
    $null=New-Item $dir -ItemType Directory
    Copy-Item -LiteralPath "$root/Смена ресурсов" -Destination "$dir/game" -Recurse
    $info=[Diagnostics.ProcessStartInfo]::new($exe)
    $info.UseShellExecute=$false
    $info.CreateNoWindow=$true
    $info.WorkingDirectory=Split-Path $exe
    $info.RedirectStandardInput=$info.RedirectStandardOutput=$info.RedirectStandardError=$true
    $info.Environment['KNE_ACCEPTANCE_FAULT']="pace-$mode"
    foreach($arg in "$dir/game",'Vulkan','--verify-endurance'){$info.ArgumentList.Add($arg)}
    $pm=$null
    $game=[Diagnostics.Process]::Start($info)
    try{
        $stderr=$game.StandardError.ReadToEndAsync()
        $timeout=[TimeSpan]::FromSeconds(10)
        do{
            $line=$game.StandardOutput.ReadLineAsync().WaitAsync($timeout).Result
            if(!$line){throw "Player failed before handshake $($stderr.Result)"}
        }while($line -notmatch '^ready (\d+)$')
        $hwnd=[IntPtr][long]$Matches[1]
        $log=$game.StandardOutput.ReadToEndAsync()
        $capture=[Diagnostics.ProcessStartInfo]::new($monitor)
        $capture.UseShellExecute=$false
        $capture.CreateNoWindow=$true
        $capture.RedirectStandardError=$true
        foreach($arg in '--process_id',"$($game.Id)",'--session_name',"KNE-Churn-$($game.Id)",
                '--timed','12','--terminate_after_timed','--terminate_on_proc_exit','--no_console_stats',
                '--no_track_input','--v1_metrics','--qpc_time','--output_file',"$dir/present.csv"){
            $capture.ArgumentList.Add($arg)
        }
        $pm=[Diagnostics.Process]::Start($capture)
        $errors=$pm.StandardError.ReadToEndAsync()
        Start-Sleep -Milliseconds 1500
        if($pm.HasExited){throw "PresentMon $($errors.Result)"}
        if([InputDesktop]::Find($game.Id) -ne $hwnd -or [InputDesktop]::GetForegroundWindow() -ne $hwnd){
            throw "Player not foreground $dir"
        }
        $bounds=[InputDesktop]::Bounds($hwnd)
        "$($game.Id) $([Diagnostics.Stopwatch]::Frequency) $($bounds[2]) $($bounds[3])"|Set-Content "$dir/trace.txt"
        $game.StandardInput.WriteLine('start')
        if(!$game.WaitForExit(30000)){throw "Timeout $dir"}
        $log.Result+$stderr.Result|Set-Content "$dir/player.log"
        if($game.ExitCode){throw "Game $($stderr.Result) $dir"}
        if(!$pm.WaitForExit(15000) -or $pm.ExitCode){throw "PresentMon failed $dir"}
    }finally{
        foreach($p in $game,$pm){
            if(!$p){continue}
            if(!$p.HasExited){$p.Kill($true);$p.WaitForExit()}
            $p.Dispose()
        }
    }
}

function Quantile($values,$q){
    $sorted=@($values|Sort-Object)
    [Math]::Round($sorted[[Math]::Ceiling($sorted.Count*$q)-1],3)
}

function Read-Trial($pair,$mode,$dir){
    $id,$freq,$w,$h=(Get-Content "$dir/trace.txt").Split(' ')
    $lines=Get-Content "$dir/player.log"
    $turns=@($lines|Where-Object {$_ -like 'turn *'})
    if('closed 402' -notin $lines -or $turns.Count -ne 400){throw "Incomplete $dir"}
    $presents=@(Import-Csv "$dir/present.csv"|Where-Object {[int]$_.ProcessID -eq [int]$id})
    # DXGI submissions can lag several paint calls. Use queue order, including
    # dropped frames. Reject missing/extra events instead of matching nearest
    # timestamps and hiding backlogs. The last present belongs to the menu.
    if($presents.Count -ne 401 -or @($presents.SwapChainAddress|Sort-Object -Unique).Count -ne 1){
        throw "Expected 400 frames and one menu on one swap chain, got $($presents.Count) in $dir"
    }
    $frames=for($j=0;$j -lt $turns.Count;$j++){
        $tag,$step,$inputQpc,$begin,$end=$turns[$j].Split(' ')
        if($tag -ne 'turn' -or [int]$step -ne $j+1 -or [long]$inputQpc -gt [long]$begin -or [long]$begin -gt [long]$end){throw "Bad input $step"}
        $event=$presents[$j]
        if([long]$event.QPCTime -lt [long]$begin -or
            ($j -and [long]$event.QPCTime -le [long]$presents[$j-1].QPCTime)){throw "Invalid queue order $step"}
        if(!$j){$first=[long]$inputQpc}
        $shown=$event.Dropped -eq '0' -and [double]$event.msUntilDisplayed -gt 0
        $paint=([long]$begin-$first)*1000.0/[long]$freq
        $returned=([long]$end-$first)*1000.0/[long]$freq
        $request=([long]$inputQpc-$first)*1000.0/[long]$freq
        $submit=([long]$event.QPCTime-$first)*1000.0/[long]$freq
        $display=if($shown){$submit+[double]$event.msUntilDisplayed}
        [pscustomobject]@{step=$step;path=$event.PresentMode;request=$request;paint=$paint;returned=$returned;submit=$submit;display=$display;latency=if($shown){$display-$request}}
    }
    $frames|Export-Csv "$dir/frames.csv" -UseQuotes AsNeeded
    $shown=@($frames|Where-Object {$null -ne $_.display})
    if($shown.Count -lt 3){throw "No display $dir"}
    $intervals=@(for($i=1;$i -lt $shown.Count;$i++){
        $delta=$shown[$i].display-$shown[$i-1].display
        if($delta -le 0){throw "Invalid timestamps $dir"}
        $delta
    })
    # Keep the whole-run distribution primary. The second half of a 400-turn
    # run provides a fixed additional window after composition has settled.
    $late=@($shown.Where({[int]$_.step -gt 200}))
    $flips=@($frames.Where({$_.path -like '*Independent Flip*'}))
    [pscustomobject]@{
        pair=$pair;mode=$mode;width=$w;height=$h;sent=$frames.Count;shown=$shown.Count
        independent=$flips.Count;firstFlip=if($flips.Count){$flips[0].step}
        lateShown=$late.Count;lateLatency99=if($late.Count){Quantile $late.latency 0.99}
        submit95=Quantile @($frames|ForEach-Object {$_.submit-$_.request}) 0.95
        queue95=Quantile @($shown|ForEach-Object {$_.display-$_.submit}) 0.95
        fps=[Math]::Round(1000*($shown.Count-1)/($shown[-1].display-$shown[0].display),2)
        p50=Quantile $intervals 0.5;p95=Quantile $intervals 0.95;p99=Quantile $intervals 0.99
        over20=@($intervals.Where({$_ -gt 20})).Count
        latency50=Quantile $shown.latency 0.5;latency95=Quantile $shown.latency 0.95;latency99=Quantile $shown.latency 0.99
    }
}
if($AnalyzeOnly){$root=(Resolve-Path $Output).Path}
else{
    $root=(New-Item $Output -ItemType Directory).FullName
    $exe=(Resolve-Path $Player).Path
    $monitor=(Resolve-Path $PresentMon).Path
    if((Get-FileHash $monitor).Hash -ne '809c339627136cb618b1c702a330045614d90bed42a9a4c74f0d817d8142845a'){throw 'Expected PresentMon 2.6.1 x64'}
    . "$PSScriptRoot/ChurnProject.ps1"
    $null=New-ChurnProject $root 399
    Add-Type -TypeDefinition ([IO.File]::ReadAllText("$PSScriptRoot/InputDesktop.cs.txt"))
    $null=[InputDesktop]::SetThreadDpiAwarenessContext(-4)
}
$rows=foreach($pair in 1..$Pairs){
    $order=if($pair%2){'before','after'}else{'after','before'}
    foreach($mode in $order){
        $dir="$root/$pair-$mode"
        if(!$AnalyzeOnly){Measure-PairMember $mode $dir}
        [pscustomobject]@{pair=$pair;mode=$mode;dir=$dir}
    }
}
$rows=foreach($run in $rows){Read-Trial $run.pair $run.mode $run.dir}
if(@($rows.width|Sort-Object -Unique).Count -ne 1 -or @($rows.height|Sort-Object -Unique).Count -ne 1){throw 'Size changed'}
$rows|Export-Csv "$root/pace.csv" -UseQuotes AsNeeded
# Preserve all drops and long samples, including startup, so the relation
# to the first Independent Flip can be inspected without the original trace.
$long=foreach($r in $rows){
    $frames=Import-Csv "$root/$($r.pair)-$($r.mode)/frames.csv"
    foreach($x in $frames){
        if(!$x.display -or [double]$x.latency -ge 28){
            [pscustomobject]@{pair=$r.pair;mode=$r.mode;step=$x.step;path=$x.path;firstFlip=$r.firstFlip
                inputToSubmit=[math]::Round([double]$x.submit-[double]$x.request,3)
                afterSubmit=if($x.display){[math]::Round([double]$x.display-[double]$x.submit,3)}
                latency=if($x.display){[math]::Round([double]$x.latency,3)}}
        }
    }
}
$long |Export-Csv "$root/long.csv" -UseQuotes AsNeeded
$rows|Format-Table

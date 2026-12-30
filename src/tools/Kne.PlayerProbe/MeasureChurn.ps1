# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output,[string]$Player,[ValidateRange(0,32)][int]$Adapter,
      [ValidateRange(1,10)][int]$Pairs=5,[switch]$CheckPixels,[ValidateSet("Baseline","Resident","Reuse")][string]$Experiment="Baseline",[string]$Api,[switch]$IsolatedChild)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if(!$IsolatedChild){
    $root=(New-Item $Output -ItemType Directory).FullName
    $exe=(Resolve-Path $Player).Path
    . "$PSScriptRoot/ChurnProject.ps1"
    $null=New-ChurnProject $root 399
    Set-Content "$root/experiment.txt" $Experiment
    if($PSBoundParameters.ContainsKey('Adapter')){
        if($Experiment -ne 'Reuse'){throw 'Adapter selection requires Vulkan reuse trials'}
        Set-Content "$root/adapter.txt" $Adapter
    }
    if($CheckPixels){Set-Content "$root/readback.txt" 'Ignore memory from the pixel check'}
    Add-Type -TypeDefinition ([IO.File]::ReadAllText("$PSScriptRoot/InputDesktop.cs.txt"))
    $code=[InputDesktop]::Run([Environment]::ProcessPath,$PSCommandPath,$root,"$Pairs",$exe,800000*$Pairs)
    if($code){Get-Content "$root/error.log";throw "Memory probe failed ($code)"}
    Get-Content "$root/progress.log"
    return
}

function Run-Trial($backend,$pair,$variant){
    $name="$pair-$backend-$variant"
    $game=Join-Path $Output $name
    Copy-Item -LiteralPath "$Output/Смена ресурсов" -Destination $game -Recurse
    $start=[Diagnostics.ProcessStartInfo]::new($Player)
    $start.UseShellExecute=$false
    $start.CreateNoWindow=$true
    $start.WorkingDirectory=Split-Path $Player
    $start.RedirectStandardOutput=$start.RedirectStandardError=$true
    $start.Environment['KNE_ACCEPTANCE_FAULT']=if($variant -eq 'default'){'memory'}else{"memory-$variant"}
    $start.Environment['KNE_CHURN_PIXELS']=if($pixels){'1'}else{'0'}
    $start.Environment['KNE_CHURN_ADAPTER']=if(Test-Path "$Output/adapter.txt"){Get-Content "$Output/adapter.txt"}else{''}
    foreach($a in $game,$backend,'--verify-endurance'){$start.ArgumentList.Add($a)}
    $p=[Diagnostics.Process]::Start($start)
    try{
        $errors=$p.StandardError.ReadToEndAsync()
        $watch=[Diagnostics.Stopwatch]::StartNew()
        $lines=[Collections.Generic.List[string]]::new()
        $gpu=@{}
        while($watch.ElapsedMilliseconds -lt 190000){
            $read=$p.StandardOutput.ReadLineAsync()
            if(!$read.Wait([Math]::Max(0,190000-[int]$watch.ElapsedMilliseconds))){break}
            $line=$read.Result
            if($null -eq $line){break}
            $lines.Add($line)
            if($line -match '^churn (\d+) images=3 bytes=16588864 '){
                $step=[int]$Matches[1]-1
                $dedicated=[GpuMemory]::Read('Dedicated')
                $shared=[GpuMemory]::Read('Shared')
                if(!$pixels -and (!$dedicated.ContainsKey($p.Id) -or !$shared.ContainsKey($p.Id))){throw "No PDH data $name $step"}
                $gpu["$step"]=@($dedicated[$p.Id],$shared[$p.Id])
            }
        }
        if(!$p.WaitForExit([Math]::Max(0,190000-[int]$watch.ElapsedMilliseconds))){throw "Timeout $name"}
        (@($lines)+$errors.Result)|Set-Content "$Output/$name.log"
        if($p.ExitCode -or "api $backend" -notin $lines -or 'closed 402' -notin $lines -or $gpu.Count -ne 20){
            throw "Incomplete run $name"
        }
        if($variant -eq 'reuse' -and !($lines -match '^texture reuse created=\d+ reused=[1-9]\d+ remaining=0$')){
            throw "No reuse or residual Vulkan memory in $name"
        }
    }finally{
        if(!$p.HasExited){$p.Kill($true);$p.WaitForExit()}
        $p.StandardOutput.Dispose()
        $p.StandardError.Dispose()
        $p.Dispose()
    }
    $columns='step,qpc,private,working,handles,regions,managed,committed,heap,fragmented,allocated,gen0,gen2,pauseTicks,textures,targets,idle,uploads,uploaded,evictions,vulkan'
    $samples=@($lines|Where-Object {$_ -like 'memory *'}|ForEach-Object {$_.Substring(7)}|ConvertFrom-Csv -Header ($columns.Split(',')))
    $expected=@(0..20|ForEach-Object {20*$_})+@('menu','disposed','collected')
    if(($samples.step -join ',') -ne ($expected -join ',')){throw "Missing memory samples $name"}
    foreach($step in 1..20){
        $expectedUploads=if($variant -eq 'resident'){22}else{2+20*$step}
        if(!$gpu.ContainsKey([string](20*$step)) -or [int]$samples[$step].uploads -ne $expectedUploads){
            throw "Unexpected upload count or missing marker $name $step"
        }
    }
    foreach($r in $samples){
        $r|Add-Member -NotePropertyMembers @{
            pair=$pair;api=$backend;variant=$variant;dedicated=if($gpu.ContainsKey($r.step)){$gpu[$r.step][0]}
            shared=if($gpu.ContainsKey($r.step)){$gpu[$r.step][1]}
        }
    }
    if($pixels){
        $images=@($lines|Where-Object {$_ -like 'background *'}|ForEach-Object {$_.Split(' ')[2]})
        if($images.Count -ne 40 -or @($images|Sort-Object -Unique).Count -ne 20 -or
            ($images[0..19] -join ',') -ne ($images[20..39] -join ',')){throw "Pixel sequence $name"}
        $key="$pair-$backend"
        if($reference.ContainsKey($key) -and $reference[$key] -ne ($images -join ',')){throw "Pixel mismatch $name"}
        $reference[$key]=$images -join ','
    }else{
        $samples|Export-Csv "$Output/memory.csv" -Append -NoTypeInformation
    }
    "$name $($watch.ElapsedMilliseconds) ms"|Add-Content "$Output/progress.log"
}
try{
    $counter=[IO.File]::ReadAllText("$PSScriptRoot/../Kne.Baseline/GpuMemory.cs")
    Add-Type -TypeDefinition ("using System; using System.Collections.Generic;`n"+$counter.Replace('internal static','public static'))
    $experiment=(Get-Content "$Output/experiment.txt").ToLowerInvariant()
    $pixels=Test-Path "$Output/readback.txt"
    $reference=@{}
    foreach($pair in 1..[int]$Api){
        $order=if($pair%2){'Vulkan','OpenGL'}else{'OpenGL','Vulkan'}
        if($experiment -eq 'reuse'){$order='Vulkan'}
        $modes=if($experiment -eq 'baseline'){'default'}
               elseif($pair%2){'default',$experiment}else{$experiment,'default'}
        foreach($backend in $order){foreach($mode in $modes){Run-Trial $backend $pair $mode}}
    }
}catch{
    "$_ $($_.ScriptStackTrace)"|Set-Content "$Output/error.log"
    exit 1
}

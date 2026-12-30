# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.2
[CmdletBinding()]
param([string]$Resident,[Parameter(Mandatory)][string]$Reuse,
      [Parameter(Mandatory)][string]$Output)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest

# Use the actual memory requirement from this adapter, not the unpadded
# pixel payload. Equal-size regions are a correlation, not an ownership tag.
$sizes=@(Get-ChildItem $Reuse -Filter '*-Vulkan-reuse.log' |
    Select-String '^texture allocation bytes=(\d+)$' | ForEach-Object {[long]$_.Matches[0].Groups[1].Value})
if($sizes.Count -ne 5 -or @($sizes|Sort-Object -Unique).Count -ne 1){throw 'Expected one image size across five reuse trials'}
$size=$sizes[0]
$steps=@(0..20|ForEach-Object {20*$_})+@('menu','disposed','collected')
$samples=[Collections.Generic.List[object]]::new()
# Follow-up trials of the allocator do not require a separate enlarged-cache run.
$experiments=if($Resident){'resident','reuse'}else{'reuse'}
$summary=foreach($series in $experiments){
    $dir=if($series -eq 'reuse'){$Reuse}else{$Resident}
    if((Get-Content "$dir/experiment.txt") -ne $series -or (Test-Path "$dir/readback.txt")){throw "Wrong series $dir"}
    $apis=if($series -eq 'reuse'){@('Vulkan')}else{@('Vulkan','OpenGL')}
    $all=Import-Csv "$dir/memory.csv"
    if($all.Count -ne 10*@($apis).Count*$steps.Count){throw "Unexpected sample count $dir"}
    foreach($api in $apis){
        foreach($pair in 1..5){
            $created=$reused=$null
            $results=@{}
            foreach($mode in 'default',$series){
                $run="$pair-$api-$mode"
                $rows=@($all|Where-Object {$_.pair -eq $pair -and $_.api -eq $api -and $_.variant -eq $mode})
                if(($rows.step -join ',') -ne ($steps -join ',')){throw "Incomplete $run"}
                foreach($i in 1..20){
                    if([long]$rows[$i].qpc -le [long]$rows[$i-1].qpc -or
                        $rows[$i].dedicated -notmatch '^\d+$' -or $rows[$i].shared -notmatch '^\d+$'){
                        throw "Incomplete sample $run $i"
                    }
                }
                $counts=@{}
                $totals=@{}
                foreach($line in Get-Content "$dir/$run.log"){
                    if($line -match '^region (\w+),(\d+),(\d+),(\d+)$'){
                        $key=$Matches[1]
                        $totals[$key]+=[long]$Matches[4]
                        if([long]$Matches[2] -eq $size){$counts[$key]=[int]$Matches[3]}
                    }
                    if($line -match '^texture reuse created=(\d+) reused=(\d+) remaining=0$'){
                        $created=[int]$Matches[1]
                        $reused=[int]$Matches[2]
                    }
                }
                if($mode -eq 'reuse' -and (!$reused -or $created+$reused -ne 400)){throw "Incomplete allocation trace $run"}
                foreach($row in $rows){
                    if($totals[$row.step] -ne [long]$row.regions){throw "Region total $run $($row.step)"}
                    $row|Add-Member -NotePropertyMembers @{series=$series;regionSize=$size;regionCount=[int]$counts[$row.step]}
                    $samples.Add($row)
                }
                $results[$mode]=$rows
            }

            # Compare matched launches within each experiment. The two sets
            # of default runs are independent. Never pool their baselines.
            $a=$results.default
            $b=$results[$series]
            if($series -eq 'reuse'){
                foreach($field in 'uploads','uploaded','textures','targets','evictions'){
                    if(($a.$field -join ',') -ne ($b.$field -join ',')){throw "Changed workload $pair $field"}
                }
            }
            $before=[long]$a[20].private-[long]$a[1].private
            $after=[long]$b[20].private-[long]$b[1].private
            [pscustomobject]@{
                series=$series;api=$api;pair=$pair
                default20=$a[1].private;default400=$a[20].private;trial20=$b[1].private;trial400=$b[20].private
                defaultGrowth=$before;trialGrowth=$after;avoidedGrowth=$before-$after
                savedAt400=[long]$a[20].private-[long]$b[20].private
                extraDedicated=[long]$b[20].dedicated-[long]$a[20].dedicated
                created=$created;reused=$reused
            }
        }
    }
}
$null=New-Item $Output -ItemType Directory
$samples|Select-Object series,api,pair,variant,step,private,working,handles,regions,regionSize,regionCount,managed,committed,heap,fragmented,allocated,gen0,gen2,pauseTicks,textures,targets,idle,uploads,uploaded,evictions,vulkan,dedicated,shared |
    Export-Csv "$Output/churn-memory.csv" -NoTypeInformation -UseQuotes AsNeeded
$summary|Export-Csv "$Output/churn-pairs.csv" -NoTypeInformation -UseQuotes AsNeeded

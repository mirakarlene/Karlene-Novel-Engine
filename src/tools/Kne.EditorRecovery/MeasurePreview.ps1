# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output,[string]$Before,[string]$After,
      [ValidateRange(1,10)][int]$Pairs=5,[switch]$IsolatedChild,[string]$Api)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if(!$IsolatedChild){
    Add-Type -TypeDefinition ([IO.File]::ReadAllText("$PSScriptRoot/../Kne.PlayerProbe/InputDesktop.cs.txt"))
    $root=(New-Item $Output -ItemType Directory).FullName
    @{before=(Resolve-Path -LiteralPath $Before).Path;after=(Resolve-Path -LiteralPath $After).Path;pairs=$Pairs}|
        ConvertTo-Json|Set-Content "$root/inputs.json"
    $exit=[InputDesktop]::Run([Environment]::ProcessPath,$PSCommandPath,$root,'Auto',
        [System.Management.Automation.Language.NullString]::Value,3600000)
    if($exit){Get-Content "$root/error.log";throw "Preview measurement failed ($exit)"}
    Get-Content "$root/summary.csv"
    return
}

try{
    $plan=Get-Content "$Output/inputs.json" -Raw|ConvertFrom-Json
    $fixtures=(Resolve-Path "$PSScriptRoot/../../KNE.Tests/Compatibility/Fixtures").Path
    foreach($pair in 1..$plan.pairs){
        foreach($backend in 'Vulkan','OpenGL'){
            $order=if($pair%2){'before','after'}else{'after','before'}
            foreach($version in $order){
                $dir="$Output/$pair-$backend-$version"
                & $plan.$version $backend $dir $fixtures --pipes *> "$dir.log"
                if($LASTEXITCODE){throw "Probe failed in $dir"}
                $report=@(Get-ChildItem $dir -Directory -Filter "$backend-*")
                if($report.Count -ne 1){throw "Missing or ambiguous report in $dir"}
                $report=$report[0].FullName
                $streams=@(Import-Csv "$report/pipes.csv")
                $types=@(Import-Csv "$report/handles.csv"|Where-Object type -eq Pipe)
                $closed=@($types|Where-Object stage -eq closed)
                $end=@($types|Where-Object stage -eq after-gc)
                $frames=@(Import-Csv "$report/cycles.csv")
                $sequence=(1..10) -join ','
                if(($streams.cycle -join ',') -ne $sequence -or ($closed.cycle -join ',') -ne $sequence -or
                   $end.Count -ne 1 -or $frames.Count -ne 12 -or $frames[-1].cycle -ne 'after-gc'){
                    throw "Incomplete run in $report"
                }
                # The first Process.Start may initialise a process-wide pipe.
                # Compare the same post-close boundary on cycles 1 and 10.
                $open=@($streams.Where({$_.inputClosed -ne 'True' -or $_.outputClosed -ne 'True' -or $_.errorClosed -ne 'True'})).Count
                $growth=[int]$closed[-1].count-[int]$closed[0].count
                [pscustomobject]@{
                    pair=$pair;api=$backend;version=$version;unclosedCycles=$open
                    pipe1=$closed[0].count;pipe10=$closed[-1].count;delta=$growth;afterGC=$end[0].count
                    handles1=$frames[0].handles;handles10=$frames[9].handles;handlesGC=$frames[-1].handles
                }|Export-Csv "$Output/summary.csv" -NoTypeInformation -Append
                if($version -eq 'after' -and ($open -or $growth -gt 0)){throw "Pipe regression in $report"}
            }
        }
    }
}catch{
    "$_ $($_.ScriptStackTrace)"|Set-Content "$Output/error.log"
    exit 1
}

# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
[CmdletBinding(DefaultParameterSetName='Complete')]
param([Parameter(Mandatory)][string]$Minimal, [Parameter(Mandatory)][string]$Full,
    [Parameter(Mandatory,ParameterSetName='Players')][switch]$PlayersOnly,
    [Parameter(Mandatory,ParameterSetName='Complete')][string]$Motion,
    [Parameter(Mandatory,ParameterSetName='Complete')][string]$Preparation,
    [Parameter(Mandatory,ParameterSetName='Complete')][string]$Recovery0,
    [Parameter(Mandatory,ParameterSetName='Complete')][string]$Recovery1,
    [Parameter(Mandatory)][string]$Output)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$target = (New-Item $Output -ItemType Directory).FullName
$raw = (New-Item "$target/input" -ItemType Directory).FullName
foreach ($project in 'min','full') {
    $source = if ($project -eq 'min') { $Minimal } else { $Full }
    foreach ($role in 'editor','export') {
        foreach ($d in Get-ChildItem "$source/$role" -Directory) {
            $folder = (New-Item "$raw/$project-$role/$($d.Name)" -ItemType Directory).FullName
            # Keep QPC precision and the join between samples while removing
            # machine-specific process ids. Never publish command lines.
            $data = Get-Content "$($d.FullName)/run.json" -Raw -Encoding utf8
            $r = $data | ConvertFrom-Json
            foreach ($sample in $r.samples) {
                $code = @{'host'=1;'lua'=2;'watchdog'=3}[$sample.name]
                $data = $data.Replace('"pid":'+$sample.pid+',','"pid":'+$code+',')
            }
            [IO.File]::WriteAllText("$folder/run.json",$data)
            Copy-Item "$($d.FullName)/display.csv" $folder
            $log = Get-Content "$($d.FullName)/log.txt" -Encoding utf8 |
                Where-Object { $_ -match ' IPC . (inspect_opening|prepare_opening) ' }
            [IO.File]::WriteAllLines("$folder/log.txt",[string[]]$log)
        }
    }
}
function Complete-PlayerPackage {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::CreateFromDirectory($raw,"$target/raw.zip")
    (Get-FileHash "$target/raw.zip").Hash | Set-Content "$target/raw.sha256" -Encoding ascii
    & "$PSScriptRoot/Replay-PlayerPairs.ps1" -Package $target -Output "$target/report" -PlayersOnly:$PlayersOnly
}
# A follow-up player run may use a different FIFO policy than the GPU
# experiment. Do not silently attach that experiment to the final binary.
if ($PSCmdlet.ParameterSetName -eq 'Players') {
    Complete-PlayerPackage
    return
}
foreach ($suite in 'motion','preparation') {
    $source = if ($suite -eq 'motion') { $Motion } else { $Preparation }
    $base = (New-Item "$raw/$suite" -ItemType Directory).FullName
    Copy-Item "$source/binaries.csv","$source/order.txt" $base
    if ($suite -eq 'preparation') { Copy-Item "$source/startup.csv" $base }
    foreach ($d in Get-ChildItem $source -Directory) {
        $folder = (New-Item "$base/$($d.Name)" -ItemType Directory).FullName
        foreach ($file in 'budget.json','step1.json','step6.json','closed.json','display.csv','interval.txt') {
            $path = Join-Path $d.FullName $file
            if (Test-Path $path) { Copy-Item $path $folder }
        }
    }
}
foreach ($index in 0,1) {
    $source = if ($index) { $Recovery1 } else { $Recovery0 }
    foreach ($mode in 'fresh','reopen') {
        $id = "$index-$mode"
        $folder = (New-Item "$raw/recovery/$id" -ItemType Directory).FullName
        Copy-Item "$source/$id/report.json","$source/binaries.csv","$source/shaders.csv" $folder
        $samples = Get-Content "$source/$id.log" | Where-Object { $_ -match '^cycles=' }
        [IO.File]::WriteAllLines("$folder/cycles.txt",[string[]]$samples)
    }
}
Complete-PlayerPackage

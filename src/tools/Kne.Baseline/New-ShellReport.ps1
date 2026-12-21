# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Keep local process IDs out of the public phase 4 host archives. Rebuild the
# reports from the normalized records and require identical measurement values.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Pair,
    [Parameter(Mandatory)][string]$Output,
    [string]$InputName = 'input',
    [string]$OrderName = 'order.txt'
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $Pair).Path
$out = (New-Item -ItemType Directory -Path $Output).FullName
$config = Get-Content "$root/machine.json" -Raw | ConvertFrom-Json
Copy-Item "$root/machine.json" $out
$rounds = Get-Content "$root/$OrderName"
if ($rounds.Count -ne 30) { throw 'Expected 30 paired launch groups' }
$rounds | Set-Content "$out/order.txt" -Encoding utf8

function Get-Values([string]$Folder) {
    Import-Csv "$Folder/samples.tsv" -Delimiter "`t" | ForEach-Object {
        @($_.run,$_.phase,$_.metric,$_.unit,$_.value) -join "`t"
    } | Sort-Object
}

foreach ($arm in 'before','after') {
    $source = "$root/$arm/$InputName"
    $stage = New-Item -ItemType Directory "$out/local-$arm/data"
    Copy-Item "$source/*.sha256" $stage.Parent.FullName
    foreach ($run in Get-ChildItem "$source/data" -Directory) {
        $dest = New-Item -ItemType Directory (Join-Path $stage.FullName $run.Name)
        $ids = @{}
        # A menu can replace the worker ten times. Sort by its own process
        # start mark, never by the native PID (which could be reused).
        $marks = Get-ChildItem "$($run.FullName)/*-marks.csv" | Sort-Object {
            [long]((Get-Content $_.FullName -First 1).Split(',')[1])
        }
        foreach ($mark in $marks) {
            $id = $mark.BaseName.Split('-')[1]
            if ($ids.ContainsKey($id)) { throw "Ambiguous process in $run" }
            $ids[$id] = $ids.Count + 1
        }
        foreach ($file in Get-ChildItem $run.FullName -File) {
            if ($file.Name -in 'display.csv','publish.csv','log.txt','done','error') {
                Copy-Item $file.FullName $dest.FullName
                continue
            }
            if ($file.Extension -ne '.csv') { continue }
            $role,$id,$kind = $file.BaseName.Split('-')
            if (!$ids.ContainsKey($id)) { throw "Missing start marker for $file" }
            $target = Join-Path $dest.FullName "$role-$($ids[$id])-$kind.csv"
            if ($kind -in 'events','window') {
                Copy-Item $file.FullName $target
                continue
            }
            $column = switch ($kind) {
                'marks' { 2 }
                'memory' { 2 }
                'gpu' { 1 }
                'ipc' { 5 }
                default { throw "Unknown record $kind" }
            }
            $records = foreach ($line in [IO.File]::ReadLines($file.FullName)) {
                $values = $line.Split(',')
                $key = $values[$column]
                if ($key -notin '0','') {
                    if (!$ids.ContainsKey($key)) { throw "Unmatched process in $file" }
                    $values[$column] = $ids[$key]
                }
                $values -join ','
            }
            [IO.File]::WriteAllLines($target, [string[]]@($records))
        }
    }
    dotnet run --file "$PSScriptRoot/Report.cs" -- $config.builds.$arm.commit "$out/$arm" $stage.Parent.FullName
    if ($LASTEXITCODE) { throw "Report failed for $arm" }
    & "$PSScriptRoot/Verify.ps1" -Report "$out/$arm" -Series Session
    if (Compare-Object (Get-Values "$root/$arm/report") (Get-Values "$out/$arm")) {
        throw "Changed sample in $arm"
    }
}
dotnet run --file "$PSScriptRoot/Compare.cs" -- "$out/before" "$out/after" "$out/before" "$out/paired.tsv"
if ($LASTEXITCODE) { throw 'Comparison failed' }

# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Package,[Parameter(Mandatory)][string]$Output,[switch]$PlayersOnly)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
[Threading.Thread]::CurrentThread.CurrentCulture = [cultureinfo]::InvariantCulture
$target = (New-Item $Output -ItemType Directory).FullName
$zip = (Resolve-Path "$Package/raw.zip").Path
if ((Get-FileHash $zip).Hash -cne (Get-Content "$Package/raw.sha256" -Raw).Trim()) { throw 'Archive hash mismatch' }
Add-Type -AssemblyName System.IO.Compression.FileSystem
$raw = "$target/raw"
[IO.Compression.ZipFile]::ExtractToDirectory($zip,$raw)
foreach ($project in 'min','full') {
    foreach ($role in 'editor','export') {
        $id = "$project-$role"
        & "$PSScriptRoot/Measure-PlayerPairs.ps1" -Source "$raw/$id" -Output "$target/$id"
        $first = Import-Csv "$target/$id/runs.csv" | Select-Object -First 1
        if ($first.project -ne "A-$project" -or $first.role -ne $role) { throw "Wrong profile $id" }
    }
}
if ($PlayersOnly) { return }
# Do not combine cached controls from different revisions of the graph
# renderer or a different WGC observer in one hardware comparison.
$binaries = (Get-FileHash "$raw/motion/binaries.csv").Hash
$shaders = (Get-FileHash "$raw/recovery/0-fresh/shaders.csv").Hash
if ((Get-FileHash "$raw/preparation/binaries.csv").Hash -ne $binaries) { throw 'Preparation binary mismatch' }
& "$PSScriptRoot/Measure-PlayerMotion.ps1" -Source "$raw/motion" -Output "$target/motion"
& "$PSScriptRoot/../Kne.GraphicsPrototype/WindowProbe/Measure-UiPreparation.ps1" -Source "$raw/preparation" -Output "$target/preparation"

# A retained device is live for samples 1..89. The 90th is the first
# sample after releasing it. Compare that point with fresh devices separately.
$recovery = foreach ($index in 0,1) {
    $adapter = $null
    foreach ($mode in 'fresh','reopen') {
        $dir = "$raw/recovery/$index-$mode"
        if ((Get-FileHash "$dir/binaries.csv").Hash -ne $binaries -or
            (Get-FileHash "$dir/shaders.csv").Hash -ne $shaders) { throw "Different control inputs $dir" }
        $r = Get-Content "$dir/report.json" -Raw | ConvertFrom-Json
        $expected = if ($mode -eq 'fresh') { 90 } else { 1 }
        if ($r.mode -ne 'Vulkan' -or $r.scenario -ne $mode -or $r.sessions -ne 90 -or $r.cycles -ne 90 -or
            $r.reads -ne 180 -or $r.faults -or !$r.Balanced -or $r.Created.device -ne $expected -or
            $r.Created.window -ne 90 -or $r.Lifetimes.Count -ne 90) { throw "Invalid recovery $dir" }
        foreach ($type in $r.Created.PSObject.Properties.Name) {
            if ($r.Created.$type -ne $r.Released.$type) { throw "Live $type in $dir" }
        }
        foreach ($life in $r.Lifetimes) {
            if ($life.Adapter) {
                if (!$adapter) { $adapter = $life.Adapter }
                if ($adapter -ne $life.Adapter) { throw "Adapter changed $dir" }
            }
        }
        $i = 0
        foreach ($line in Get-Content "$dir/cycles.txt") {
            $i++
            if ($line -notmatch '^cycles=(\d+) balanced=(True|False) handles=(\d+) threads=(\d+) ws=(\d+) private=(\d+) allocated=(\d+) managed=(\d+) gen2=(\d+)$' -or
                [int]$Matches[1] -ne $i -or [bool]::Parse($Matches[2]) -ne ($mode -eq 'fresh' -or $i -eq 90)) {
                throw "Invalid sample $dir/$i"
            }
            [pscustomobject]@{adapter=$adapter;mode=$mode;cycle=$i;devices=$expected;balanced=$Matches[2]
                handles=$Matches[3];threads=$Matches[4];working=[long]$Matches[5]/1MB;private=[long]$Matches[6]/1MB
                allocated=[long]$Matches[7]/1MB;managed=[long]$Matches[8]/1MB;gen2=$Matches[9]}
        }
        if ($i -ne 90 -or !$adapter) { throw "Missing samples $dir" }
    }
}
if (@($recovery.adapter | Sort-Object -Unique).Count -ne 2) { throw 'Expected two adapters' }
$recovery | Export-Csv "$target/recovery.csv" -NoTypeInformation -Encoding utf8

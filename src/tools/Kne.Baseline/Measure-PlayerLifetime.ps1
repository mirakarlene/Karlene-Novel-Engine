# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Source,[Parameter(Mandatory)][string]$Output,
    [string[]]$Series=@('baseline','reuse'), [int[]]$Adapters=@(0,1), [switch]$Retained)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
[Threading.Thread]::CurrentThread.CurrentCulture=[cultureinfo]::InvariantCulture
$dest=(New-Item $Output -ItemType Directory).FullName
$samples=[Collections.Generic.List[object]]::new()
$times=[Collections.Generic.List[object]]::new()
function Get-MedianMs([long[]]$Values) {
    [array]::Sort($Values)
    return ($Values[41]+$Values[42])/20000.0
}
$rows=foreach ($variant in $Series) {
    if ((Get-FileHash "$Source/$variant/shaders.csv").Hash -ne (Get-FileHash "$Source/$($Series[0])/shaders.csv").Hash) {
        throw 'Control shaders changed'
    }
    foreach ($adapter in $Adapters) {
        foreach ($mode in 'fresh','reopen') {
            $id="$variant/$adapter-$mode"
            $folder="$Source/$id"
            $report=Get-Content "$folder/report.json" -Raw | ConvertFrom-Json
            $cycles=@(Import-Csv "$folder/lifetime.csv")
            $log=Get-Content "$folder.log"
            $devices=if ($mode -eq 'fresh') { 90 } else { 1 }
            $created=@($log -match '^programs=created$').Count
            $reused=@($log -match '^programs=reused$').Count
            if ($cycles.Count -ne 90 -or !$report.Balanced -or $report.reads -ne 180 -or
                $report.cycles -ne 90 -or $report.sessions -ne 90 -or $report.faults -or
                $report.Created.device -ne $devices -or $report.Released.device -ne $devices -or
                ($variant -ne 'baseline' -and ($created -ne $devices -or $reused -ne 90-$devices))) {
                throw "Invalid lifecycle $id"
            }
            $handles=@{}
            foreach ($line in $log -match '^cycles=') {
                if ($line -match '^cycles=(\d+) .*handles=(\d+) ') { $handles[$matches[1]]=[int]$matches[2] }
            }
            foreach ($i in 1..90) {
                $c=$cycles[$i-1]
                if ([int]$c.cycle -ne $i -or [long]$c.openTicks -le 0 -or [long]$c.playTicks -le 0 -or
                    !$handles.ContainsKey("$i")) { throw "Invalid cycle $id $i" }
                $times.Add([pscustomobject]@{run=$id;cycle=$i;openTicks=$c.openTicks;playTicks=$c.playTicks;handles=$handles["$i"]})
            }
            foreach ($i in 1,5,30,60,90) {
                foreach ($phase in 'playing','closed') {
                    $snap=Get-Content "$folder/$phase-$i.json" -Raw|ConvertFrom-Json
                    $census=@($log -match "^snapshot=$i phase=$phase ")
                    if ($census.Count -ne 1 -or $census[0] -notmatch ' event=(\d+) ') { throw "Missing census $id $phase $i" }
                    $samples.Add([pscustomobject]@{
                        run=$id;cycle=$i;phase=$phase;events=$matches[1];ws=$snap.ws;private=$snap.priv
                        dedicated=$snap.dedicated;shared=$snap.sharedBytes
                    })
                }
            }
            # Exclude warm-up and the last cycle, when the slot itself
            # is retired. Retain all 90 samples for independent analysis.
            $steady=$cycles[5..88]
            $sorted=[long[]]$steady.openTicks
            [array]::Sort($sorted)
            [pscustomobject]@{
                run=$id;devices=$devices;reused=$reused;coldMs=$cycles[0].openTicks/10000.0
                openMs=Get-MedianMs $steady.openTicks;open95=$sorted[79]/10000.0
                playMs=Get-MedianMs $steady.playTicks;handles5=$handles['5'];handles89=$handles['89'];handles90=$handles['90']
            }
        }
    }
}
$rows|Export-Csv "$dest/lifetime.csv" -NoTypeInformation
$times|Export-Csv "$dest/cycles.csv" -NoTypeInformation
$samples|Export-Csv "$dest/memory.csv" -NoTypeInformation
Copy-Item "$Source/$($Series[0])/shaders.csv" $dest
if ($Retained) {
    # Separate pressure from starting a session and replacing the chain.
    # The window stays open until the end of both control series.
    $controls=foreach ($adapter in $Adapters) {
        foreach ($mode in 'restart','surfaces') {
            $id="$mode-$adapter"
            $r=Get-Content "$Source/$id/report.json" -Raw|ConvertFrom-Json
            if (!$r.Balanced -or $r.cycles -ne 90 -or $r.reads -ne 180 -or $r.faults -or
                $r.Created.device -ne 1 -or $r.Created.window -ne 1 -or $r.Created.surface -ne 1) {
                throw "Invalid retained window $id"
            }
            $log=Get-Content "$Source/$id.log"
            foreach ($line in $log -match '^snapshot=') {
                if ($line -notmatch '^snapshot=(\d+) phase=(\w+) .* event=(\d+) ') { throw $line }
                $i,$phase,$events=$matches[1],$matches[2],$matches[3]
                $s=Get-Content "$Source/$id/$phase-$i.json" -Raw|ConvertFrom-Json
                [pscustomobject]@{
                    run=$id;cycle=$i;phase=$phase;events=$events;ws=$s.ws;private=$s.priv
                    dedicated=$s.dedicated;shared=$s.sharedBytes;totalChains=$r.Created.chain
                }
            }
        }
    }
    if ($controls.Count -ne 20*$Adapters.Count) { throw 'Incomplete retained window series' }
    $controls|Export-Csv "$dest/retained.csv" -NoTypeInformation
}

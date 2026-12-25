# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

[CmdletBinding()]
param([Parameter(Mandatory)][string]$Folder, [string]$Output = $Folder)
$ErrorActionPreference='Stop'
[Threading.Thread]::CurrentThread.CurrentCulture=[Globalization.CultureInfo]::InvariantCulture
$run=Get-Content "$Folder/budget.json" -Raw | ConvertFrom-Json
# Windows PowerShell also runs the player measurements. Index numeric
# frame keys once without relying on PowerShell 7's -AsHashtable.
$times=@{}
foreach ($phase in $run.phases.PSObject.Properties) { $times[$phase.Name]=$phase.Value }
if (!$run.phases -or (Get-Content "$Folder/interval.txt" -Raw).Trim() -ne '0') { throw 'Expected a stamped capture' }
$issued=@{}
foreach ($tick in $run.raw) { $issued[[int]$tick.Frame]=$tick }
$last=0
$lastHash=$null
$previousWave=$null
$rows=foreach ($point in Import-Csv "$Folder/display.csv") {
    $time=[long]$point.time100ns
    if ($time -lt $run.start -or $time -ge $run.end) { continue }
    $id=[int]$point.frame
    $tick=$issued[$id]
    if (!$id -or !$tick -or $id -lt $last -or $tick.begin -gt $time-$run.start) {
        throw "Unrecognised or out-of-order frame $id at $time"
    }
    if (!$times.Contains([string]$id)) { throw "Missing shader time for $id" }
    $shader=[long]$times[[string]$id]
    # The scanline factor is proportional to sin(pi*(y+8*t)).
    # At pixel centres its time-dependent part is +/- cos(8*pi*t).
    # Retain this difference independently of frame and hash equality.
    $wave=[Math]::Cos(8*[Math]::PI*$shader/1e7)
    # Count gaps only between actual observations. Neither boundary of
    # the ten-second window is a promise of zero composition latency.
    [pscustomobject]@{
        at100ns=$time-$run.start; frame=$id; shader100ns=$shader
        waveDelta=$(if ($null -ne $previousWave) { [Math]::Abs($wave-$previousWave) })
        red=$point.red; hash=$point.hash; repeatedId=$id -eq $last
        missing=$(if ($last) { [Math]::Max(0,$id-$last-1) } else { 0 })
        sameColour=$point.hash -eq $lastHash
    }
    $previousWave=$wave
    $last=$id
    $lastHash=$point.hash
}
if ($rows.Count -lt 2 -or $rows[0].at100ns -gt 5000000 -or
    $rows[-1].at100ns -lt $run.end-$run.start-5000000) { throw 'Incomplete observation' }
$rows | Export-Csv "$Output/stamps.csv" -NoTypeInformation
$summary=[pscustomobject]@{
    api=$run.mode; issued=@($run.raw | Where-Object Phase -eq 'motion').Count
    samples=$rows.Count; repeatedId=@($rows | Where-Object repeatedId).Count
    missing=($rows | Measure-Object missing -Sum).Sum
    sameColourNewId=@($rows | Where-Object { $_.sameColour -and !$_.repeatedId }).Count
}
$summary | Export-Csv "$Output/stamp-summary.csv" -NoTypeInformation
$summary

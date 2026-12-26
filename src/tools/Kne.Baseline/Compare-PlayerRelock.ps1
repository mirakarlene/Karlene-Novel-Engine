# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Source, [Parameter(Mandatory)][string]$Output)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
[Threading.Thread]::CurrentThread.CurrentCulture = [cultureinfo]::InvariantCulture
$dest = (New-Item $Output -ItemType Directory).FullName
$details = [Collections.Generic.List[object]]::new()

# Keep both scheduling orders. The driver's sync flags can change without
# any application request. Preserve those events even in a short run.
$rows = foreach ($series in 'historical','before','control','reverse','forward','return','heldOld','heldNew') {
    # Keep the older uninterrupted VRR run visible. Do not pool it with
    # the new reference runs where the driver's sync flags changed.
    $pack = if ($series -eq 'historical') { "$Source/../phase-8-cadence/phase" } else { "$Source/$series" }
    if ((Get-FileHash "$pack/raw.zip").Hash -ne (Get-Content "$pack/raw.sha256")) { throw "SHA-256: $series" }
    Expand-Archive -LiteralPath "$pack/raw.zip" -DestinationPath "$dest/$series"
    $report = "$dest/$series/report"
    & "$PSScriptRoot/Measure-PlayerCadence.ps1" -Source "$dest/$series" -Output $report -PhaseOnly
    $times = Import-Csv "$report/timings.csv"
    foreach ($event in (Import-Csv "$report/tails.csv")) {
        $details.Add(($event | Select-Object @{n='series';e={$series}},*))
    }
    foreach ($run in (Import-Csv "$report/runs.csv")) {
        $name = $run.run
        $config = Import-Csv "$dest/$series/$name/cadence.csv"
        $held = $null -ne $config.PSObject.Properties['holdSample'] -and $config.holdSample -eq '1'
        if ($held -ne ($series -like 'held*')) { throw "Wrong polling profile for $series/$name" }
        $phase = @(Import-Csv "$report/$name.csv")
        $shifts = @($phase.ForEach({ [math]::Abs([double]$_.shiftMs) }))
        $display = $times.Where({$_.run -eq $name -and $_.metric -eq 'display'})
        $submit = $times.Where({$_.run -eq $name -and $_.metric -eq 'submit'})
        [pscustomobject]@{
            series=$series; clock=$name.Split('-')[-1]; vrr=$run.vrr
            shown=$run.shown; fps=$run.shownFps; dropped=$run.dropped
            pairs=$phase.Count; maxShiftMs=($shifts | Measure-Object -Maximum).Maximum
            over50us=$shifts.Where({$_ -gt .05}).Count
            restored=$phase.Where({$_.wasCurrent -eq 'False' -and $_.current -eq 'True'}).Count
            wakeOver20=$phase.Where({[double]$_.intervalMs -gt 20}).Count
            submitP99=$submit.p99; displayP95=$display.p95; displayP99=$display.p99; displayMax=$display.max
            shownOver20=$run.over20; shownOver40=$run.over40; flagChanges=$run.flagChanges
            gcPauseMs=$run.gcPauseMs; responseMs=$run.responseMs
            cpuMsPerSecond=$run.cpuMsPerSecond; gpuMsPerSecond=$run.gpuMsPerSecond
        }
    }
}
$rows | Export-Csv "$dest/comparison.csv" -NoTypeInformation
$details | Export-Csv "$dest/tails.csv" -NoTypeInformation

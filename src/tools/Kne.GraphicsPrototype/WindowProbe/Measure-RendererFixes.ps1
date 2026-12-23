# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Run after Test-Budget (replay and long) and Test-Recovery -Reopen.
# A cold GL delay can move to another frame. Preserve the worst record
# and the longest gap independently of the original frame 445.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Replay,
      [Parameter(Mandatory)][string]$Long,
      [Parameter(Mandatory)][string]$Reopen,
      [Parameter(Mandatory)][string]$Output)
$ErrorActionPreference = 'Stop'
[Threading.Thread]::CurrentThread.CurrentCulture = [Globalization.CultureInfo]::InvariantCulture
$out = (New-Item -ItemType Directory -Path $Output).FullName
function Get-SampleRank($Sorted, [double]$Fraction) {
    $Sorted[[math]::Ceiling($Fraction*$Sorted.Count)-1]
}

function Get-MotionRun($Directory, $Round, $Api, $Seconds) {
    $data = Get-Content -LiteralPath "$Directory/$Round/$Api/budget.json" -Raw | ConvertFrom-Json
    $frames = @($data.raw | Where-Object Phase -eq 'motion')
    $original = @($frames | Where-Object Frame -eq 445)
    if (!$data.Balanced -or $data.live -or $data.mode -ne $Api -or $data.seconds -ne $Seconds -or
        $data.commands.Count -ne 10 -or $original.Count -ne 1 -or $frames.Count -lt $Seconds*10 -or
        $null -eq $data.sourceHits -or $data.sourceHits -lt $frames.Count-1) {
        throw "Incomplete replay $Round/$Api"
    }
    $worst = $frames[0]
    $maxGap = 0
    $gaps = for ($i=1; $i -lt $frames.Count; $i++) {
        $frame = $frames[$i]
        $gap = ($frame.sent-$frames[$i-1].sent)/10000.0
        if ($gap -le 0) { throw 'Non-monotonic submission' }
        if ($frame.record -gt $worst.record) { $worst = $frame }
        if ($gap -gt $maxGap) { $maxGap = $gap; $last = $frame.Frame }
        $gap
    }
    $sorted = @($gaps | Sort-Object)
    [pscustomobject]@{
        seconds=$Seconds; round=$Round; api=$Api; sent=$frames.Count
        openMs=$data.open/10000.0
        p95Ms=Get-SampleRank $sorted .95; p99Ms=Get-SampleRank $sorted .99
        record95Ms=Get-SampleRank @($frames.record | Sort-Object) .95
        gpu95Ms=Get-SampleRank @($frames.gpu | Sort-Object) .95
        maxGapMs=$maxGap; gapEndFrame=$last
        worstRecordFrame=$worst.Frame; recordMs=$worst.record; gpuMs=$worst.gpu
        frame445Ms=$original[0].record; sourceHits=$data.sourceHits
        targetCreates=$data.stats.TargetCreates; uploads=$data.Uploads
    }
}

$timings = foreach ($api in 'vk','gl','reserve') {
    foreach ($round in 1..5) { Get-MotionRun $Replay $round $api 10 }
    Get-MotionRun $Long 1 $api 90
}
$timings | Sort-Object seconds,round,api | Export-Csv "$out/timing.csv"

$cycles = foreach ($case in 'fresh','reopen') {
    $report = Get-Content -LiteralPath "$Reopen/vk-$case/report.json" -Raw | ConvertFrom-Json
    $expected = if ($case -eq 'fresh') { 90 } else { 1 }
    if (!$report.Balanced -or $report.cycles -ne 90 -or $report.Created.device -ne $expected -or
        $report.Created.surface -ne 90 -or $report.Created.chain -ne 90) { throw "Invalid route $case" }
    $pattern = '^cycles=(\d+) balanced=(True|False) handles=(\d+) threads=(\d+) ws=(\d+) private=(\d+)'
    $samples = @(Select-String -LiteralPath "$Reopen/vk-$case.txt" -Pattern $pattern)
    if (($samples.Matches | ForEach-Object { $_.Groups[1].Value }) -join ',' -ne '1,5,10,20,30,60,90') {
        throw "Incomplete cycle series $case"
    }
    foreach ($sample in $samples) {
        $g = $sample.Matches[0].Groups
        [pscustomobject]@{
            route=$case; cycle=$g[1].Value; balanced=$g[2].Value; handles=$g[3].Value
            threads=$g[4].Value; workingSetBytes=$g[5].Value; privateBytes=$g[6].Value
        }
    }
}
$cycles | Export-Csv "$out/windows.csv"

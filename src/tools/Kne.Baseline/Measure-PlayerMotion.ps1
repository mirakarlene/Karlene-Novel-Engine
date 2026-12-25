# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Source, [Parameter(Mandatory)][string]$Output)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
[Threading.Thread]::CurrentThread.CurrentCulture = [cultureinfo]::InvariantCulture
$target = (New-Item $Output -ItemType Directory).FullName
function Get-Intervals($id, $kind, $points) {
    if ($points.Count -lt 2) { throw "No intervals $id/$kind" }
    $values = for ($i=1; $i -lt $points.Count; $i++) {
        $delta = ([long]$points[$i] - [long]$points[$i-1]) / 10000
        if ($delta -le 0) { throw "Non-monotonic $id/$kind" }
        $delta
    }
    $s = @($values | Sort-Object)
    [pscustomobject]@{run=$id;signal=$kind;count=$points.Count
        p50=$s[[math]::Ceiling($s.Count*.50)-1];p95=$s[[math]::Ceiling($s.Count*.95)-1]
        p99=$s[[math]::Ceiling($s.Count*.99)-1];maximum=$s[-1]}
}
$costs = @()
$intervals = foreach ($id in 'vk-10-False','vk-10-True','gl-10-False','gl-10-True','gl-90-True','vk-90-True') {
    $dir = "$Source/$id"
    $r = Get-Content "$dir/budget.json" -Raw | ConvertFrom-Json
    # Older recordings predate phasePercent. Reject only an active sweep.
    if ($r.PSObject.Properties['phasePercent'] -and $null -ne $r.phasePercent) { throw "Diagnostic sweep $id" }
    $frames = @($r.raw | Where-Object Phase -eq 'motion')
    $observed = $id.EndsWith('True')
    if ("$($r.mode)-$($r.seconds)-$observed" -cne $id -or !$r.Balanced -or !$r.warm -or
        $r.live -or !$r.lidara -or $r.Uploads -ne 3 -or $r.motionHits -ne $frames.Count -or
        $r.end-$r.start -ne 10000000*$r.seconds -or $r.commands.Count -ne 10) { throw "Unexpected run $id" }
    Get-Intervals $id 'submit' $frames.sent
    $visible = $null
    if ($observed) {
        $out = (New-Item "$target/$id" -ItemType Directory).FullName
        $null = & "$PSScriptRoot/../Kne.GraphicsPrototype/WindowProbe/Measure-Stamp.ps1" -Folder $dir -Output $out
        $rows = Import-Csv "$out/stamps.csv"
        # Consecutive frame numbers with identical colour are a legitimate
        # scanline extremum. Preserve the two cadence measures separately.
        Get-Intervals $id 'frame' @($rows | Where-Object repeatedId -eq 'False' | ForEach-Object at100ns)
        Get-Intervals $id 'colour' @($rows | Where-Object sameColour -eq 'False' | ForEach-Object at100ns)
        $first = ($r.raw | Where-Object Phase -eq 'step6').Frame
        $effect = Import-Csv "$dir/display.csv" | Where-Object { [int]$_.frame -ge $first } | Select-Object -First 1
        if (!$effect -or [long]$effect.time100ns -lt $r.trigger) { throw "Missing effect $id" }
        $visible = ([long]$effect.time100ns - $r.trigger)/10000
    }
    # Transition samples follow the motion interval and have their own targets.
    $a = $r.memory | Where-Object point -eq start
    $b = $r.memory | Where-Object point -eq end
    if (!$a -or !$b -or $a.layout.Measured -ne $b.layout.Measured -or
        $a.layout.Commands -ne $b.layout.Commands) { throw "Layout changed during motion $id" }
    $gpu = Get-Content "$dir/step6.json" -Raw | ConvertFrom-Json
    $closed = Get-Content "$dir/closed.json" -Raw | ConvertFrom-Json
    $costs += [pscustomobject]@{run=$id;graph=$r.commands[5].graph/10000;submit=($r.published-$r.trigger)/10000
        visible=$visible;gpuMean=($frames|Measure-Object gpu -Average).Average
        cpuMs=$b.cpuMs-$a.cpuMs;allocated=$b.allocated-$a.allocated
        privateStart=$a.priv/1MB;privateEnd=$b.priv/1MB;handlesStart=$a.handles;handlesEnd=$b.handles
        dedicated=$(if ($null -ne $gpu.dedicated) { $gpu.dedicated/1MB })
        shared=$(if ($null -ne $gpu.sharedBytes) { $gpu.sharedBytes/1MB })
        afterClose=$(if ($null -ne $closed.dedicated) { $closed.dedicated/1MB })
        measured=$b.layout.Measured;commands=$b.layout.Commands;uploads=$r.Uploads}
}
$intervals | Export-Csv "$target/intervals.csv" -NoTypeInformation
$costs | Export-Csv "$target/costs.csv" -NoTypeInformation

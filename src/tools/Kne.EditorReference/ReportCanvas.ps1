# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.0
param([Parameter(Mandatory)][string]$Root)
$ErrorActionPreference='Stop'
# Export-Csv formats numbers using the thread culture, whereas PowerShell
# casts imported strings with the invariant culture. Keep reports portable.
function Format-Us([double]$Value) {
    $Value.ToString('0.####',[Globalization.CultureInfo]::InvariantCulture)
}
function Get-P95([double[]]$Values) {
    if (!$Values.Count) { throw 'Empty series' }
    [math]::Round(($Values | Sort-Object)[[math]::Ceiling(.95*$Values.Count)-1],3)
}
$raw=Join-Path $Root 'canvas.csv'
if (Test-Path -LiteralPath $raw) {
    $rows=Import-Csv $raw
    $pm=Import-Csv (Join-Path $Root 'present.csv')
    if (@($pm.ProcessID | Sort-Object -Unique).Count -ne 1) { throw 'Expected one test host' }
    $work=@()
    $shows=@()
    foreach ($route in 'Vulkan-SDL','Vulkan-WPF','OpenGL-SDL','OpenGL-WPF') {
        $steps=@($rows | Where-Object route -eq $route)
        if ($steps.Count -lt 2) { throw "No motion on $route" }
        $hz=[long]$steps[0].frequency
        $zero=[long]$steps[0].start
        $stop=[long]$steps[-1].start+$hz/60
        # The WPF window also exists while SDL is active. Only D3D9
        # belongs to WPF here. Reject ambiguous presentation streams.
        $events=@($pm | Where-Object {
            [long]$_.QPCTime -ge $zero -and [long]$_.QPCTime -lt $stop -and
            (($_.Runtime -eq 'D3D9') -eq $route.EndsWith('-WPF'))
        } | Sort-Object { [long]$_.QPCTime })
        if (@($events | Group-Object Runtime,SwapChainAddress).Count -ne 1) { throw "Missing or ambiguous stream on $route" }
        $work+=foreach ($s in $steps) {
            [pscustomobject]@{
                route=$route; frame=$s.frame; width=$s.width; height=$s.height; dpi=$s.dpi
                visible=$s.visible; wires=$s.wires; commands=$s.commands
                startUs=Format-Us (([long]$s.start-$zero)*1e6/$hz)
                treeUs=Format-Us (([long]$s.ready-[long]$s.start)*1e6/$hz)
                submitUs=Format-Us (([long]$s.end-[long]$s.ready)*1e6/$hz)
            }
        }
        $shows+=foreach ($p in $events) {
            [pscustomobject]@{
                route=$route; runtime=$p.Runtime; mode=$p.PresentMode; dropped=$p.Dropped
                presentUs=Format-Us (([long]$p.QPCTime-$zero)*1e6/$hz)
                untilUs=Format-Us ([double]$p.msUntilDisplayed*1000)
            }
        }
    }
    $work | Export-Csv (Join-Path $Root 'steps.csv') -UseQuotes AsNeeded
    $shows | Export-Csv (Join-Path $Root 'shows.csv') -UseQuotes AsNeeded
}
# The two clocks share an origin per route but WPF may merge updates.
# Never pair Present N to update N or infer physical input latency.
$work=Import-Csv (Join-Path $Root 'steps.csv')
$shows=Import-Csv (Join-Path $Root 'shows.csv')
foreach ($route in 'Vulkan-SDL','Vulkan-WPF','OpenGL-SDL','OpenGL-WPF') {
    $frames=@($work | Where-Object route -eq $route)
    $events=@($shows | Where-Object route -eq $route)
    $shown=@($events | Where-Object dropped -eq '0')
    if ($frames.Count -lt 2 -or $shown.Count -lt 2) { throw "Incomplete series on $route" }
    if (@($shown | Where-Object { [double]$_.untilUs -le 0 -or [double]$_.untilUs -gt 1e7 }).Count) {
        throw "Invalid display time on $route"
    }
    if (@($frames.frame | Sort-Object -Unique).Count -ne $frames.Count) { throw 'Duplicate frame' }
    $times=@($shown | ForEach-Object { [double]$_.presentUs+[double]$_.untilUs } | Sort-Object)
    $intervals=for ($i=1;$i -lt $times.Count;$i++) { ($times[$i]-$times[$i-1])/1000 }
    [pscustomobject]@{
        route=$route; width=$frames[0].width; height=$frames[0].height; dpi=$frames[0].dpi
        updates=$frames.Count; presents=$events.Count; shown=$shown.Count
        treeP95=Get-P95 ($frames | ForEach-Object { [double]$_.treeUs/1000 })
        submitP95=Get-P95 ($frames | ForEach-Object { [double]$_.submitUs/1000 })
        presentToDisplayP95=Get-P95 ($shown | ForEach-Object { [double]$_.untilUs/1000 })
        intervalP95=Get-P95 $intervals
        above25=@($intervals | Where-Object { $_ -gt 25 }).Count
        max=[math]::Round(($intervals | Measure-Object -Maximum).Maximum,3)
    }
}

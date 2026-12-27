# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.0
param([Parameter(Mandatory)][string]$Root)

$ErrorActionPreference = 'Stop'
if (Test-Path $Root) { throw 'Expected a new directory' }
$dir = (New-Item -ItemType Directory -Path $Root).FullName
Set-Content "$dir/window.csv" 'width,frequency','640,1000000'
foreach ($route in 'WPF','Vulkan','OpenGL') {
    $ticks = @('tick,frame,submit,returned,gen0')
    $events = @('tick,id')
    $pm = @('tick,dropped,apiMs,readyMs,displayMs')
    foreach ($frame in 1..5) {
        $at = 20000*$frame
        $ticks += "$at,$frame,$at,$($at+100),0"
        $offset = 0
        foreach ($id in 11060,11027,11028,11032,11033,11034,11035) {
            $offset += 1000
            $events += "$($at+$offset),$id"
        }
        # The third present is dropped. A fourth begins before its bracket
        # and a fifth bracket contains two calls. None can count as a link.
        $call = $at + $(if ($frame -eq 4) { 5900 } else { 6500 })
        $pm += "$call,$([int]($frame -eq 3)),0.1,0.2,15"
        if ($frame -eq 5) { $pm += "$($call+1),0,0.1,0.2,16" }
    }
    $ticks | Set-Content "$dir/$route-ticks.csv"
    $events | Set-Content "$dir/$route-etw.csv"
    $pm | Set-Content "$dir/$route-display.csv"
}
$results = @(& "$PSScriptRoot/ReportComposition.ps1" -Root $dir)
if ($results.Count -ne 3) { throw 'Missing route' }
foreach ($r in $results) {
    if ($r.changed -ne 5 -or $r.displayed -ne 5 -or $r.dropped -ne 1 -or $r.matched -ne 2 -or
        $r.total50 -ne '21.500' -or $r.commit50 -ne '0.900') { throw 'Invalid composition correlation' }
}
Set-Content "$dir/WPF-display.csv" 'tick,dropped,apiMs,readyMs,displayMs'
try {
    & "$PSScriptRoot/ReportComposition.ps1" -Root $dir
    throw 'Accepted an invisible control'
}
catch {
    if ($_.Exception.Message -ne 'No motion on WPF') { throw }
}
'Composition correlation OK'

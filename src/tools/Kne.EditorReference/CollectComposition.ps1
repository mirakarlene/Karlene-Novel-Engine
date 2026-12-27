# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.0
param([Parameter(Mandatory)][string]$Root,[Parameter(Mandatory)][string]$Output,[string]$Plain)

$ErrorActionPreference = 'Stop'
$run = Import-Csv "$Root/run.csv"
$events = Import-Csv "$Root/wpf-events.csv"
$pm = Import-Csv "$Root/present.csv"
if (@($run).Count -ne 1 -or [long]$run.frequency -le 0 -or [int]$run.tier -eq 0) { throw 'Invalid run' }
if ($Plain) {
    $baseline = Import-Csv "$Plain/run.csv"
    foreach ($field in 'width','height','w','h','frequency','tier','dpi') {
        if ($baseline.$field -ne $run.$field) { throw "Different control $field" }
    }
}
if (Select-String -Path "$Root/present.log" -Pattern '(lost|dropped)\s+\d+\s+events|\d+ events lost') { throw 'Check PresentMon loss' }
# Only one host window is visible. Fail rather than pick the busiest
# swap chain or silently merge unrelated output from the same process.
if (@($pm | Group-Object SwapChainAddress).Count -ne 1) { throw 'Expected one swap chain' }
foreach ($p in $pm) {
    if ($p.ProcessID -ne $run.pid -or $p.Runtime -ne 'D3D9' -or
        $p.PresentMode -ne 'Composed: Copy with GPU GDI') { throw 'Unexpected presentation route' }
}
if (Test-Path $Output) { throw 'Choose a new report directory' }
$dir = (New-Item -ItemType Directory -Path $Output).FullName
$run | Select-Object width,height,w,h,dpi,frequency,tier | Export-Csv "$dir/window.csv" -UseQuotes AsNeeded
foreach ($route in 'WPF','Vulkan','OpenGL') {
    $rows = Import-Csv "$Root/$route.csv"
    [long]$zero = $rows[0].begin
    [long]$finish = $rows[0].end
    if ($finish-$zero -ne 5*[long]$run.frequency) { throw "Invalid duration $route" }
    # Keep a guard interval around both edges for in-flight presents.
    $start = $zero - [long]$run.frequency/5
    $stop = $finish + [long]$run.frequency/5
    $ticks = [Collections.Generic.List[string]]::new()
    $ticks.Add('tick,frame,submit,returned,gen0')
    foreach ($r in $rows) {
        if ([long]$r.stamp -lt $start) { continue }
        $stamp = [long]$r.stamp-$zero
        $sent = if ([long]$r.submit) { [long]$r.submit-$zero } else { '' }
        $end = if ([long]$r.returned) { [long]$r.returned-$zero } else { '' }
        $ticks.Add("$stamp,$($r.frame),$sent,$end,$($r.gen0)")
    }
    $etw = [Collections.Generic.List[string]]::new()
    $etw.Add('tick,id')
    foreach ($e in $events) {
        $at = [long]$e.qpc
        if ($at -ge $start -and $at -lt $stop -and $e.id -in 11027,11028,11032,11033,11034,11035,11060) {
            $etw.Add("$($at-$zero),$($e.id)")
        }
    }
    $display = [Collections.Generic.List[string]]::new()
    $display.Add('tick,dropped,apiMs,readyMs,displayMs')
    foreach ($p in $pm) {
        $at = [long]$p.QPCTime
        if ($at -ge $start -and $at -lt $stop) {
            $display.Add("$($at-$zero),$($p.Dropped),$($p.msInPresentAPI),$($p.msUntilRenderComplete),$($p.msUntilDisplayed)")
        }
    }
    if ($etw.Count -lt 2 -or $display.Count -lt 2) { throw "No WPF activity for $route" }
    [IO.File]::WriteAllLines("$dir/$route-ticks.csv",$ticks)
    [IO.File]::WriteAllLines("$dir/$route-etw.csv",$etw)
    [IO.File]::WriteAllLines("$dir/$route-display.csv",$display)
    if ($Plain) {
        # Without tracing the application knows only when it requested an
        # update. Keep this control separate from actual Windows presents.
        $plainRows = Import-Csv "$Plain/$route.csv"
        $begin = [long]$plainRows[0].begin
        if ([long]$plainRows[0].end-$begin -ne 5*[long]$run.frequency) { throw 'Bad control length' }
        $control = [Collections.Generic.List[string]]::new()
        $control.Add('tick,frame')
        foreach ($r in $plainRows) {
            if ([long]$r.stamp -ge $begin -and [long]$r.submit -gt 0) {
                $control.Add("$([long]$r.stamp-$begin),$($r.frame)")
            }
        }
        if ($control.Count -lt 3) { throw 'Empty control' }
        [IO.File]::WriteAllLines("$dir/$route-plain.csv",$control)
    }
}

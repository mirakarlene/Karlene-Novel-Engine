# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output,[Parameter(Mandatory)][string]$Player,
      [Parameter(Mandatory)][string]$PresentMon,
      [ValidateSet('Vulkan','OpenGL','Fallback','Auto')][string[]]$Routes=@('Vulkan','OpenGL'),
      [ValidateSet(10,90)][int]$Seconds=10,[ValidateRange(1,10)][int]$Rounds=1)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
[Threading.Thread]::CurrentThread.CurrentCulture=[Globalization.CultureInfo]::InvariantCulture
if ((Get-FileHash $PresentMon).Hash -ne '809c339627136cb618b1c702a330045614d90bed42a9a4c74f0d817d8142845a') {
    throw 'Expected PresentMon 2.6.1 x64'
}
$Player=(Resolve-Path $Player).Path
$PresentMon=(Resolve-Path $PresentMon).Path
$Output=(New-Item $Output -ItemType Directory).FullName
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type -TypeDefinition ([IO.File]::ReadAllText("$PSScriptRoot/InputDesktop.cs.txt"))
$counter=[IO.File]::ReadAllText("$PSScriptRoot/../Kne.Baseline/GpuMemory.cs")
Add-Type -TypeDefinition ("using System; using System.Collections.Generic;`n"+$counter.Replace('internal static','public static'))
$Interactive=$false # Address WM_* to this HWND. Never move the desktop cursor.
. "$PSScriptRoot/InputActions.ps1"
function Step([string]$message) { [IO.File]::AppendAllText("$dir/steps.log","$message`n") }
function Stamp { [Diagnostics.Stopwatch]::GetTimestamp() }
$frequency=[Diagnostics.Stopwatch]::Frequency
function Sample([string]$label) {
    $gpu=[GpuMemory]::Read('Dedicated')
    $shared=[GpuMemory]::Read('Shared')
    foreach ($process in $playerProcess,$worker) {
        $process.Refresh()
        $id=$process.Id
        [pscustomobject]@{
            stage=$label; role=if ($id -eq $worker.Id) {'worker'} else {'player'}
            qpc=Stamp; cpu=$process.TotalProcessorTime.TotalMilliseconds
            ws=$process.WorkingSet64; private=$process.PrivateMemorySize64; handles=$process.HandleCount
            dedicated=if ($gpu.ContainsKey($id)) {$gpu[$id]}
            shared=if ($shared.ContainsKey($id)) {$shared[$id]}
        } | Export-Csv "$dir/memory.csv" -Append -NoTypeInformation
    }
}
function Percentile($sorted,$p) { $sorted[[Math]::Ceiling($sorted.Count*$p)-1] }
function Measure-Route([string]$route,[int]$round) {
    $dir=(New-Item "$Output/$round-$route" -ItemType Directory).FullName
    $game="$dir/Cmotion"
    Copy-Item "$PSScriptRoot/../../KNE.Tests/Compatibility/Fixtures/C" $game -Recurse
    $shader="$game/game/negative.kneshader"
    [IO.File]::WriteAllText($shader,[IO.File]::ReadAllText($shader).Replace('ShaderInvert','ShaderScanlines'))
    $info=[Diagnostics.ProcessStartInfo]::new($Player)
    $info.UseShellExecute=$false
    $info.RedirectStandardError=$true
    $info.RedirectStandardOutput=$true
    $info.ArgumentList.Add($game)
    $info.ArgumentList.Add($(if ($route -eq 'Fallback') {'Auto'} else {$route}))
    if ($route -eq 'Fallback') { $info.Environment['SDL_VULKAN_LIBRARY']="$dir/missing.dll" }
    $worker=$monitor=$null
    $t0=Stamp
    $playerProcess=[Diagnostics.Process]::Start($info)
    try {
        $errors=$playerProcess.StandardError.ReadToEndAsync()
        $window=Wait-Until 'window' {
            $h=[InputDesktop]::Find($playerProcess.Id)
            if ($h -ne 0) { $h }
        }
        $null=Control start
        $ready=Stamp
        $api=$playerProcess.StandardOutput.ReadLineAsync().WaitAsync([TimeSpan]::FromSeconds(5)).Result
        $expected=if ($route -in 'Auto','Vulkan') {'Vulkan'} else {'OpenGL'}
        if ($api -ne "api $expected") { throw "Unexpected API $api" }
        $pidLine=$playerProcess.StandardOutput.ReadLineAsync().WaitAsync([TimeSpan]::FromSeconds(5)).Result
        if ($pidLine -notmatch '^worker-start (\d+)$') { throw $pidLine }
        $worker=[Diagnostics.Process]::GetProcessById([int]$Matches[1])
        $log=$playerProcess.StandardOutput.ReadToEndAsync()
        $bounds=[InputDesktop]::Bounds($window)
        Sample menu
        Click-Control start
        $null=Control speaker 'Мира'
        Start-Sleep -Milliseconds 400
        $request=Stamp
        Click-Control body
        $null=Control body 'Инверсия'
        $effect=Stamp
        $capture=[Diagnostics.ProcessStartInfo]::new($PresentMon)
        $capture.UseShellExecute=$false
        $capture.CreateNoWindow=$true
        $capture.RedirectStandardError=$true
        foreach ($arg in '--process_id',"$($playerProcess.Id)",'--session_name',"KNE-$($playerProcess.Id)",
                 '--timed',"$($Seconds+4)",'--terminate_after_timed','--no_console_stats',
                 '--no_track_input','--v1_metrics','--qpc_time','--output_file',"$dir/present.csv") {
            $capture.ArgumentList.Add($arg)
        }
        $monitor=[Diagnostics.Process]::Start($capture)
        $monitorError=$monitor.StandardError.ReadToEndAsync()
        Start-Sleep -Seconds 2
        if ($monitor.HasExited) { throw $monitorError.Result }
        Sample warm
        $start=Stamp
        $stop=$start+$Seconds*$frequency
        $background=0
        do {
            if ([InputDesktop]::GetForegroundWindow() -ne $window) { $background++ }
            Start-Sleep -Milliseconds 100
        } while ((Stamp) -lt $stop)
        Sample effect
        $null=Control body 'Инверсия'
        Click-Control body
        $null=Control start
        Sample back
        Click-Control exit
        if (!$playerProcess.WaitForExit(6000) -or $playerProcess.ExitCode -or !$worker.HasExited) { throw 'Unclean shutdown' }
        [IO.File]::WriteAllText("$dir/player.log",$log.Result + $errors.Result)
        if (!$monitor.WaitForExit(8000)) { throw 'PresentMon did not stop in time' }
        if ($monitor.ExitCode) { throw "PresentMon $($monitorError.Result)" }
        # Select only this PID and a single swapchain. Differences between
        # successive display timestamps exclude dropped submissions.
        $sent=@(Import-Csv "$dir/present.csv" | Where-Object {
            [int]$_.ProcessID -eq $playerProcess.Id -and [long]$_.QPCTime -ge $start -and [long]$_.QPCTime -lt $stop
        })
        $shown=@($sent | Where-Object { $_.Dropped -eq '0' -and [double]$_.msUntilDisplayed -gt 0 })
        if ($shown.Count -lt 3 -or @($sent.SwapChainAddress|Sort-Object -Unique).Count -ne 1) {
            throw "Invalid display trace $($shown.Count)/$($sent.Count)"
        }
        $time=@($shown | ForEach-Object { ([long]$_.QPCTime-$start)*1000.0/$frequency+[double]$_.msUntilDisplayed })
        $intervals=@(for ($i=1;$i -lt $time.Count;$i++) { $time[$i]-$time[$i-1] }) | Sort-Object
        if ($intervals[0] -le 0) { throw 'Non-monotonic display timestamps' }
        $row=[pscustomobject]@{
            round=$round; route=$route; api=$expected; seconds=$Seconds; width=$bounds[2]; height=$bounds[3]
            startMs=[Math]::Round(($ready-$t0)*1000/$frequency,2)
            effectMs=[Math]::Round(($effect-$request)*1000/$frequency,2)
            frequency=$frequency; first=$start; until=$stop; background=$background
            sent=$sent.Count; shown=$shown.Count; fps=$shown.Count/$Seconds
            p50=Percentile $intervals 0.5; p95=Percentile $intervals 0.95
            p99=Percentile $intervals 0.99; max=$intervals[-1]
            over20=@($intervals.Where({$_ -gt 20})).Count
        }
        $row | Export-Csv "$Output/runs.csv" -NoTypeInformation -Append
        if ($background) { throw "Window lost foreground during $round $route" }
        $row
    } finally {
        foreach ($child in $monitor,$playerProcess) {
            if (!$child) { continue }
            if (!$child.HasExited) { $child.Kill($true); $child.WaitForExit() }
            $child.Dispose()
        }
        if ($worker) { $worker.Dispose() }
    }
}
$dpi=[InputDesktop]::SetThreadDpiAwarenessContext(-4)
try {
    for ($i=1;$i -le $Rounds;$i++) {
        $order=$Routes.Clone()
        if ($i%2 -eq 0) { [Array]::Reverse($order) }
        foreach ($route in $order) { Measure-Route $route $i }
    }
} finally { $null=[InputDesktop]::SetThreadDpiAwarenessContext($dpi) }

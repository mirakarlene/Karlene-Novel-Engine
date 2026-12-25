# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Source, [Parameter(Mandatory)][string]$Output)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
[Threading.Thread]::CurrentThread.CurrentCulture = [cultureinfo]::InvariantCulture
$target = (New-Item $Output -ItemType Directory).FullName
function Get-Median($data) {
    $sorted = @($data | Sort-Object)
    if ($sorted.Count -ne 5) { throw 'Five complete rounds required' }
    $sorted[2]
}
function Get-Counter($value, $scale) {
    if ($null -ne $value) { [double]$value / $scale }
}
$routes = 'wpf','vulkan','opengl','fallback'
$blocks = 'aa','forward','reverse'
$expected = @('auto-0-auto','both-0-both')
foreach ($i in 1..5) {
    $order = $blocks.Clone()
    if ($i % 2 -eq 0) { [array]::Reverse($order) }
    foreach ($block in $order) {
        $group = $routes.Clone()
        if ($block -eq 'reverse' -or ($block -eq 'aa' -and $i % 2 -eq 0)) { [array]::Reverse($group) }
        foreach ($route in $group) { $expected += "$block-$i-$route" }
    }
}
if (@(Get-ChildItem $Source -Directory).Count -ne $expected.Count) { throw 'Incomplete or mixed series' }
$last = 0
$rows = foreach ($key in $expected) {
    $run = Get-Content "$Source/$key/run.json" -Raw -Encoding utf8 | ConvertFrom-Json
    $identity = "$($run.role)/$($run.project)/$($run.Width)/$($run.Height)/$($run.frequency)"
    if (!$last) { $configuration = $identity }
    $api = switch ($run.route) {
        'auto' { 'Lidara/Vulkan' }
        'vulkan' { 'Lidara/Vulkan' }
        'opengl' { 'Lidara/OpenGL' }
        'fallback' { 'Lidara/OpenGL' }
        default { 'Wpf' }
    }
    $request = switch ($run.route) {
        'wpf' { 'Wpf/CommandLine api=Auto/CommandLine' }
        'opengl' { 'Lidara/CommandLine api=OpenGL/CommandLine' }
        'vulkan' { 'Lidara/CommandLine api=Vulkan/CommandLine' }
        default { 'Lidara/CommandLine api=Auto/CommandLine' }
    }
    if ($identity -ne $configuration -or $run.start -le $last -or
        "$($run.series)-$($run.round)-$($run.route)" -cne $key -or
        !$run.selected.StartsWith("$($run.role) shell=$request route=$api ") -or
        !$run.selected.Contains('result=selected ') -or
        $run.selected -cnotin $run.events -or
        ($run.route -ne 'wpf' -and !($run.events -match "result=$($run.project) features=")) -or
        ($run.route -in 'both','fallback' -and !($run.events -match 'route=Lidara/Vulkan reason=surface-unavailable')) -or
        ($run.route -eq 'both' -and !($run.events -match 'route=Lidara/OpenGL reason=surface-unavailable'))) {
        throw "Unexpected order or route in $key"
    }
    if ($run.shown -gt $run.ready -or $run.ready -gt $run.begin -or $run.begin -gt $run.end -or
        $run.end -ge $run.input -or $run.changed -ge $run.closed) { throw "Invalid clock $key" }
    $last = $run.start + $run.closed * $run.frequency / 1000.0
    foreach ($set in $run.samples,$run.dialogue) {
        if (($set.name | Sort-Object) -join ',' -cne 'host,lua,watchdog') { throw "Process set $key" }
    }
    foreach ($set in $run.dialogue,$run.managed) {
        if (Compare-Object @($run.samples.pid) @($set.pid)) { throw "PID mismatch $key" }
    }
    # Recompute response from WGC's system QPC clock. Starting capture
    # after the menu is ready makes the first sample an upper bound only.
    $before = $null
    $latency = $null
    $epoch = $run.start * 1000.0 / $run.frequency
    foreach ($sample in Import-Csv "$Source/$key/display.csv") {
        $at = [long]$sample.time100ns / 10000.0 - $epoch
        if ($at -lt $run.input) { $before = $sample.hash }
        elseif ($before -and $sample.hash -ne $before) { $latency = $at - $run.input; break }
    }
    if (!$latency -or [math]::Abs($latency - $run.response) -gt 0.001 -or
        [math]::Abs($at - $run.changed) -gt 0.001) { throw "Invalid WGC response $key" }
    $hostProcess = $run.samples | Where-Object name -eq host
    $runtime = $run.managed | Where-Object pid -eq $hostProcess.pid
    $ipc = @{}
    foreach ($line in Get-Content "$Source/$key/log.txt" -Encoding utf8) {
        if ($line -match ' IPC . (inspect_opening|prepare_opening) . ([0-9.]+) . . RAM') {
            $ipc[$Matches[1]] = 1000 * [double]$Matches[2]
        }
    }
    if ($ipc.Count -ne 2) { throw "Missing IPC stages $key" }
    [pscustomobject]@{
        role=$run.role;project=$run.project;size="$($run.Width)x$($run.Height)";block=$run.series
        round=$run.round;route=$run.route;actual=$api;shown=$run.shown;ready=$run.ready;response=$latency
        selection=[double]($run.selected.Split('=')[-1]);sampleSpan=$run.end-$run.begin
        inspect=$ipc.inspect_opening;prepare=$ipc.prepare_opening
        private=($run.samples | Measure-Object bytes -Sum).Sum/1MB
        dialogue=($run.dialogue | Measure-Object bytes -Sum).Sum/1MB
        hostPrivate=$hostProcess.bytes/1MB;hostWorking=$hostProcess.working/1MB;handles=$hostProcess.handles
        cpu=($run.samples | Measure-Object cpu -Sum).Sum;hostJit=$runtime.jit;hostAllocated=$runtime.allocated/1MB
        dedicated=Get-Counter $run.dedicated 1MB;shared=Get-Counter $run.shared 1MB;gpu=Get-Counter $run.gpu 10000
    }
}
$rows | Export-Csv "$target/runs.csv" -NoTypeInformation -Encoding utf8
# AA contrasts two independent WPF positions. Comparisons always subtract
# the WPF of that exact block and round, never a median of unrelated runs.
$summary = foreach ($metric in 'ready','response','selection','inspect','prepare','private','dialogue','hostWorking','handles','cpu','hostJit','hostAllocated','dedicated','shared','gpu') {
    $index = @{}
    foreach ($row in $rows) { $index["$($row.block)-$($row.round)-$($row.route)"] = $row.$metric }
    if ($index.Values -contains $null) { Write-Warning "Unavailable sensor $metric"; continue }
    $noise = foreach ($i in 1..5) { $index["forward-$i-wpf"] - $index["aa-$i-wpf"] }
    foreach ($block in 'forward','reverse') {
        foreach ($route in $routes) {
            $values = foreach ($i in 1..5) { $index["$block-$i-$route"] }
            $diff = foreach ($i in 1..5) { $values[$i-1] - $index["$block-$i-wpf"] }
            $delta = Get-Median $diff
            $limit = ($noise | ForEach-Object { [math]::Abs($_) } | Measure-Object -Maximum).Maximum
            $worse = @($diff | Where-Object { $_ -gt 0 }).Count
            [pscustomobject]@{metric=$metric;block=$block;route=$route;median=Get-Median $values
                delta=$delta;positive=$worse;aaMin=($noise|Measure-Object -Minimum).Minimum
                aaMax=($noise|Measure-Object -Maximum).Maximum;review=$delta -gt $limit -or $worse -eq 5}
        }
    }
}
$summary | Export-Csv "$target/pairs.csv" -NoTypeInformation -Encoding utf8

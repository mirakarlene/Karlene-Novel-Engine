# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

[CmdletBinding()]
param([Parameter(Mandatory)][string]$Source)
$ErrorActionPreference = 'Stop'
[System.Threading.Thread]::CurrentThread.CurrentCulture = [cultureinfo]::InvariantCulture
function Get-Percentile($Values,[double]$P) {
    $sorted = @($Values | Sort-Object)
    if (!$sorted.Count) { throw 'Empty sample' }
    [math]::Round($sorted[[math]::Ceiling($P*$sorted.Count)-1],4)
}
foreach ($mode in 'first','run','bare') {
    foreach ($file in 'input.json','glyphs.json') {
        if ((Get-FileHash "$Source/$mode-vk/$file").Hash -ne (Get-FileHash "$Source/$mode-gl/$file").Hash) {
            throw "$mode different $file"
        }
    }
    foreach ($api in 'vk','gl') {
        $path = "$Source/$mode-$api"
        $e = Get-Content "$path/events.json" -Raw | ConvertFrom-Json
        $rows = @(Import-Csv "$path/ticks.csv")
        $log = Get-Content "$path.txt" -Raw
        if ($log -notmatch 'Cmotion reads=3 frames=(\d+) ' -or [int]$Matches[1] -ne $rows.Count -or
            $rows[-1].phase -ne 'clear' -or $rows[-1].frame -ne $rows.Count -or
            $e.Uploads -ne 2 -or $log -notmatch 'hostReadbacks=0 ' -or $log -notmatch 'readback=False') { throw "Invalid $path" }
        $index = 0
        foreach ($row in $rows) {
            if ([int]$row.frame -ne (++$index) -or [long]$row.end100ns -lt [long]$row.submitted100ns -or
                [long]$row.submitted100ns -lt [long]$row.start100ns -or [double]$row.gpu -lt 0) { throw "Invalid sample $path" }
        }
        $stats = [ordered]@{mode=$mode; api=$api; missed=$e.Missed; publishMs=($e.published-$e.trigger)/10000}
        $motion = @($rows | Where-Object phase -eq 'motion')
        if ($mode -ne 'first') {
            if ($e.trigger-$e.idle -lt 100000000 -or $e.end-$e.start -ne 100000000 -or $motion.Count -lt 2) { throw 'Intervals' }
            $stats.idle = @($rows | Where-Object { [long]$_.start100ns -ge $e.idle -and [long]$_.start100ns -lt $e.trigger }).Count
            $stats.draws = $motion.Count
            foreach ($key in 'prepare','fence','acquire','recordSubmit','gpu','present') {
                $values = @($motion | ForEach-Object { [double]$_.$key })
                $stats[$key+'95'] = Get-Percentile $values .95
            }
        }
        if ($mode -ne 'bare') {
            # Count changes of the external 1x8 region, not capture callbacks.
            $observed = @(Import-Csv "$path/display.csv")
            $previous = $null
            $changes = @(foreach ($r in $observed) {
                if ($null -ne $previous -and $r.hash -ne $previous) { [long]$r.time100ns }
                $previous = $r.hash
            })
            $first = $changes | Where-Object { $_ -gt $e.published -and $_ -lt $e.end } | Select-Object -First 1
            if (!$first -or [long]$observed[0].time100ns -ge $e.trigger) { throw "No visible response $path" }
            $stats.visibleMs = ($first-$e.trigger)/10000
            if ($mode -eq 'run') {
                $draws = @($changes | Where-Object { $_ -ge $e.start -and $_ -lt $e.end })
                if ($draws.Count -lt 2) { throw 'No visible motion' }
                $dt = @(for ($i=1;$i -lt $draws.Count;$i++) { ($draws[$i]-$draws[$i-1])/10000 })
                $stats.samples = @($observed | Where-Object { [long]$_.time100ns -ge $e.start -and [long]$_.time100ns -lt $e.end }).Count
                $stats.same = $stats.samples - $draws.Count
                $stats.changedHz = $draws.Count/10
                $stats.p95 = Get-Percentile $dt .95
                $stats.p99 = Get-Percentile $dt .99
                $stats.max = Get-Percentile $dt 1
                foreach ($limit in 16.67,33.33) {
                    $stats["over${limit}Pct"] = [math]::Round(100*@($dt | Where-Object { $_ -gt $limit }).Count/$dt.Count,2)
                }
            }
        }
        # A fixed schema keeps columns from later scenarios in Export-Csv.
        foreach ($k in 'idle','draws','prepare95','fence95','acquire95','recordSubmit95','gpu95','present95','visibleMs','samples','same','changedHz','p95','p99','max','over16.67Pct','over33.33Pct') {
            if (!$stats.Contains($k)) { $stats[$k] = $null }
        }
        [pscustomobject]$stats
    }
}

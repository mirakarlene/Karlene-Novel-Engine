# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Report,
    [ValidateSet('Full', 'Additional', 'Smoke', 'FollowUp', 'Session', 'SessionNonMotion', 'SessionMotion')] [string] $Series = 'Full'
)

$ErrorActionPreference = 'Stop'
$runs = @(Import-Csv -Delimiter "`t" -LiteralPath "$Report/runs.tsv")
$metrics = @{}
foreach ($row in Import-Csv -Delimiter "`t" -LiteralPath "$Report/samples.tsv") {
    $key = "$($row.run)/$($row.phase)/$($row.metric)"
    $metrics[$key] = [double]::Parse($row.value, [cultureinfo]::InvariantCulture)
    if (![double]::IsFinite($metrics[$key]) -or $metrics[$key] -lt 0) { throw "Invalid measurement $key" }
}

# Check the Cartesian product explicitly. A missing slow run must not silently
# improve the median. PDH counters are optional on unsupported machines.
$matrix = [ordered]@{}
if ($Series -ne 'Additional') { $matrix.Cmotion = 'export,vm,scene' }
if ($Series -eq 'Full') {
    $matrix.A = 'export,vm'
    $matrix.C = 'export,vm,scene,frame'
}
if ($Series -eq 'SessionMotion') {
    $matrix.Cmotion = 'export'
} elseif ($Series -in 'Session','SessionNonMotion') {
    if ($Series -eq 'SessionNonMotion') { $matrix.Remove('Cmotion') }
    else { $matrix.Cmotion = 'export' }
    $matrix.A = 'export'
    $matrix.B = 'export'
    $matrix.E = 'export'
    $matrix.D = 'scene'
} elseif ($Series -ne 'Smoke') {
    $matrix.B = 'export,vm'
    $matrix.D = 'vm,scene'
    if ($Series -ne 'FollowUp') { $matrix.E = 'export' }
    foreach ($id in 'Clive','Cflat','Cblind') { $matrix[$id] = 'vm' }
}
if ($Series -eq 'FollowUp') {
    $matrix.Cmotion = 'export'
    $matrix.A = 'export'
    $matrix.B = 'vm'
    $matrix.D = 'scene'
}

$expected = 0
$pairs = if ($Series -eq 'Smoke') { 1 } else { 5 }
foreach ($id in $matrix.Keys) {
    $control = $id -in 'Clive','Cflat','Cblind'
    $caches = if ($control) { 'probe' } else { 'first','repeat' }
    foreach ($role in $matrix[$id].Split(',')) {
        foreach ($round in 1..$pairs) {
            foreach ($cache in $caches) {
                $expected++
                $run = "$id-$role-$round-$cache"
                $entry = @($runs.Where({ $_.run -ceq $run }))
                if ($entry.Count -ne 1 -or $entry[0].fixtureSHA256 -cnotmatch '^[A-F0-9]{64}$') { throw $run }
                $primary = if ($role -in 'frame','scene') { 'preview_line' }
                    elseif ($id -in 'B','D','E') { 'process_line' } else { 'start_line' }
                if (!$metrics["$run/latency/$primary"]) { throw "Missing $primary in $run" }
                if ($id -eq 'A' -and !$metrics["$run/ten/player_ws"]) { throw "Missing returns in $run" }
                if (!$id.StartsWith('C') -or $role -eq 'frame') { continue }
                if (!$metrics["$run/latency/shader_publish"]) { throw "Missing first publication in $run" }
                if ($id -ne 'Cblind' -and !$metrics["$run/latency/shader_visible"]) { throw "Missing WGC in $run" }
                if ($control -or ($id -eq 'Cmotion' -and $cache -eq 'repeat')) {
                    $seconds = if ($control) { 5 } elseif ($Series -eq 'Smoke') { 3 } elseif ($Series -in 'Session','SessionMotion') { 10 } else { 30 }
                    if ($metrics["$run/motion/interval"] -lt ($seconds - 0.05) -or
                        !$metrics["$run/motion/publish_p95"] -or
                        (!$control -and $metrics["$run/idle/interval"] -lt ($seconds - 0.05))) {
                        throw "Incomplete sample in $run"
                    }
                }
            }
        }
    }
}
if ($runs.Count -ne $expected) { throw "Expected $expected runs, found $($runs.Count)" }
$motion = @($runs.Where({ ($_.run -split '-')[0] -in 'Cmotion','Clive','Cblind' }).fixtureSHA256 | Sort-Object -Unique)
if ($Series -ne 'SessionNonMotion' -and ($motion.Count -ne 1 -or $motion[0] -in $runs.Where({ $_.run -like 'Cflat-*' }).fixtureSHA256)) {
    throw 'Motion fixture mismatch'
}
Write-Output "Verified $expected launches ($Series)."

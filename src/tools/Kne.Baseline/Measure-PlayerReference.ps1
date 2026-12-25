# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.4
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Report, [Parameter(Mandatory)][string]$Output, [switch]$MotionControl)
$ErrorActionPreference='Stop'
$root=(New-Item -ItemType Directory -Path $Output).FullName
$runs=Import-Csv "$Report/runs.tsv" -Delimiter "`t"
$rows=Import-Csv "$Report/samples.tsv" -Delimiter "`t"
$ipc=Import-Csv "$Report/ipc.tsv" -Delimiter "`t"
$expected=if ($MotionControl) { 10 } else { 60 }
if ($runs.Count -ne $expected) { throw "Expected $expected launches" }
$metrics=@{}
foreach ($row in $rows) {
    $key="$($row.run)/$($row.phase)/$($row.metric)"
    if ($metrics.ContainsKey($key)) { throw "Duplicate $key" }
    $metrics[$key]=[double]$row.value
}

# Compare launch positions within the same pair. Both start in a new
# process with empty data. Neither a warm OS cache nor zero VRAM is assumed.
function Read-Measurement($run,$field) {
    if ($field -like '*/combined_private') {
        $phase=$field.Split('/')[0]
        return (Read-Measurement $run "$phase/player_private") + (Read-Measurement $run "$phase/worker_private")
    }
    $key="$run/$field"
    if (!$metrics.ContainsKey($key) -or ![double]::IsFinite($metrics[$key])) { throw "Missing $key" }
    return $metrics[$key]
}
$byRun=$ipc | Group-Object run -AsHashTable -AsString
$pairs=foreach ($id in 'A','B','Cmotion') {
    if ($MotionControl -and $id -ne 'Cmotion') { continue }
    $inputs=@($runs.Where({$_.run -like "$id-*" }).fixtureSHA256 | Sort-Object -Unique)
    if ($inputs.Count -ne 1 -or $inputs[0] -cnotmatch '^[A-F0-9]{64}$') { throw "Fixture $id" }
    foreach ($role in 'export','vm') {
        if ($MotionControl -and $role -ne 'vm') { continue }
        $fields=@('latency/process_visible','line/player_ws','line/worker_ws','line/combined_private')
        if ($role -eq 'vm') { $fields+='line/editor_private' }
        if ($id -eq 'B') { $fields+='latency/process_line' }
        else { $fields+='latency/process_menu','latency/start_line','menu/combined_private' }
        if ($id -eq 'A') { $fields+='ten/combined_private' }
        if ($id -eq 'Cmotion') {
            $fields+='latency/shader_publish','latency/shader_visible','latency/publish_visible','effect/combined_private',
                'motion/player_cpu','motion/worker_cpu','motion/player_allocated','motion/player_gen0',
                'motion/shader.wpf.capture_ms','motion/shader.wpf.rasterize_ms','motion/shader.wpf.copy_ms',
                'motion/gpu.texture.upload_size','motion/gpu.readback_size','motion/gpu.readback_ms',
                'motionEnd/combined_private','motion/visible_fps','motion/publish_fps',
                'motion/visible_p50','motion/visible_p95','motion/visible_p99','motion/visible_max',
                'motion/publish_p95','motion/composed','motion/changed','motion/published'
            foreach ($gpu in 'effect/player_dedicated','effect/player_shared') {
                if ((1..5).Where({ !$metrics.ContainsKey("$id-$role-$_-first/$gpu") -or
                        !$metrics.ContainsKey("$id-$role-$_-repeat/$gpu") }).Count -eq 0) { $fields+=$gpu }
            }
        }
        foreach ($round in 1..5) {
            $key="$id-$role-$round"
            foreach ($side in 'first','repeat') {
                $run="$key-$side"
                if ($runs.Where({ $_.run -ceq $run }).Count -ne 1) { throw "Missing $run" }
                $commands=$byRun[$run].command
                if (!$commands) { throw "No IPC $run" }
                if ($id -eq 'B' -and ($commands -join ',') -cne 'inspect_opening,prepare_opening,start') {
                    throw "Choice sequence $run"
                }
                if ($id -eq 'A') {
                    # The last return prepares a fresh worker without starting another story.
                    $cycle='inspect_opening,prepare_opening,start,advance,'
                    if (($commands -join ',') -cne (($cycle * 10)+'inspect_opening,prepare_opening')) { throw "Restart sequence $run" }
                }
                if ($id -eq 'Cmotion' -and ((Read-Measurement $run 'motion/interval') -lt 9.95 -or
                    (Read-Measurement $run 'idle/interval') -lt 0.95 -or
                    ($commands -join ',') -cne 'inspect_opening,prepare_opening,start,advance')) {
                    throw "Incomplete motion $run"
                }
            }
            foreach ($field in $fields) {
                $x=Read-Measurement "$key-first" $field
                $y=Read-Measurement "$key-repeat" $field
                [pscustomobject]@{fixture=$id;role=$role;metric=$field;pair=$round;first=$x;repeat=$y;delta=[math]::Round($y-$x,6)}
            }
        }
    }
}
function Write-Measurements($data,$file) {
    # Keep CSV decimal separators identical on Russian and English machines.
    $culture=[cultureinfo]::CurrentCulture
    try {
        [cultureinfo]::CurrentCulture=[cultureinfo]::InvariantCulture
        $data | Export-Csv $file
    } finally { [cultureinfo]::CurrentCulture=$culture }
}
Write-Measurements $pairs "$root/pairs.csv"
# Freeze the largest absolute paired difference before collecting Lidara data.
# Even below this level, five regressions in the same direction require review.
$bounds=$pairs | Group-Object fixture,role,metric -Culture en-US | ForEach-Object {
    $g=$_.Group
    if ($g.Count -ne 5) { throw $_.Name }
    $span=($g.delta | ForEach-Object {[math]::Abs($_)} | Measure-Object -Maximum).Maximum
    [pscustomobject]@{fixture=$g[0].fixture;role=$g[0].role;metric=$g[0].metric;
        first=($g.first|Sort-Object)[2];repeat=($g.repeat|Sort-Object)[2];
        medianDelta=($g.delta|Sort-Object)[2];maxAbsDelta=$span}
}
Write-Measurements $bounds "$root/bounds.csv"
Write-Output "$expected launches, $($pairs.Count) paired measurements"

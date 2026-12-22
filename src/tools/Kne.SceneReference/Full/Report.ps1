# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Input directories are local, freshly completed runs. Only validated files
# and relative times enter the report. Never copy player logs, PIDs or saves.
[CmdletBinding()]
param([string]$Reference, [string]$Timing, [Parameter(Mandatory)][string]$Output)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
[Threading.Thread]::CurrentThread.CurrentCulture = [cultureinfo]::InvariantCulture
if (!$Reference -and !$Timing) { throw 'Expected at least one series' }
$dir = (New-Item -ItemType Directory -Path $Output).FullName
function Test-Order($root,$mode,$expected) {
    $actual = Get-Content "$root/order.txt"
    if ((Get-Content "$root/mode.txt") -ne $mode -or ($actual -join ' ') -cne ($expected -join ' ')) { throw "$mode incomplete or reordered" }
    foreach ($id in $expected) {
        [xml]$result = Get-Content "$root/$id.trx" -Raw
        $c = $result.TestRun.ResultSummary.Counters
        if ($c.total -ne 1 -or $c.passed -ne 1) { throw "Missing $id" }
    }
}
if ($Reference) {
    Test-Order $Reference reference @('first-1280','first-960','repeat-1280','repeat-960')
    $refs = (New-Item -ItemType Directory "$dir/references").FullName
    $rows = foreach ($width in 1280,960) {
        [void](New-Item -ItemType Directory "$refs/$width")
        $files = @('scene.json','session.json','night.png','main.krl','lines.kneshader','strong.kneshader','scene-performance.json')
        $files += 'dialogue','motion','choice','main','overlay','lines','phase125','strong','restore','after','menu' | ForEach-Object { "$_.png" }
        if ($width -eq 1280) { $files += 'controls.json','controls.png','transitions.json','transitions.png' }
        foreach ($file in $files) {
            $first = "$Reference/first-$width/$file"
            $hash = (Get-FileHash $first).Hash
            $other = (Get-FileHash "$Reference/repeat-$width/$file").Hash
            if ($hash -cne $other) { throw "Non-repeatable $width/$file" }
            Copy-Item $first "$refs/$width/$file"
            "$width/$file`t$hash`t$other"
        }
    }
    @("file`tfirst`trepeat") + $rows | Set-Content "$refs/comparison.tsv"
    Push-Location "$PSScriptRoot/../../.."
    try {
        dotnet run --file "$PSScriptRoot/Replay.cs" -- $refs
        if ($LASTEXITCODE) { throw 'Replay failed' }
    } finally { Pop-Location }
}
if (!$Timing) { return }
$plan = foreach ($round in 1..5) {
    if ($round % 2 -eq 1) { "$round-A"; "$round-B" } else { "$round-B"; "$round-A" }
}
Test-Order $Timing timing $plan
if ($Reference -and (Get-Content "$Reference/sha.txt") -ne (Get-Content "$Timing/sha.txt")) { throw 'Revision mismatch' }
$plan | Set-Content "$dir/order.txt"
Get-Content "$Timing/sha.txt" | Set-Content "$dir/revision.txt"
function Get-Rank($numbers, $fraction) {
    $sorted = @($numbers | Sort-Object)
    if (!$sorted.Count) { throw 'Empty sample' }
    $sorted[[math]::Ceiling($fraction * $sorted.Count)-1]
}
function Get-Gaps($times) {
    if ($times.Count -lt 2 -or $times[0] -lt 0 -or $times[-1] -ge 100000000) { throw 'Invalid bounds' }
    for ($i=1; $i -lt $times.Count; $i++) {
        if ($times[$i] -le $times[$i-1]) { throw 'Invalid timestamps' }
        ($times[$i]-$times[$i-1])/10000
    }
}
$stages = 'before','opening','dialogue','motion','choice','main','overlay','lines','strong','save','restore','after','menu','closed'
$local = 'dialogue','motion','choice','main','overlay','lines','strong','restore','after','menu' | ForEach-Object { "local-$_" }
$stats = [Collections.Generic.List[object]]::new()
$series = [Collections.Generic.List[object]]::new()
$metrics = foreach ($id in $plan) {
    $m = Get-Content "$Timing/$id/motion.json" -Raw | ConvertFrom-Json
    $records = @(Get-Content "$Timing/$id/timing.json" -Raw | ConvertFrom-Json)
    if (($records.step -join ' ') -cne (($stages + $local) -join ' ')) { throw "Missing event $id" }
    foreach ($row in $records) {
        $row | Add-Member -NotePropertyName id -NotePropertyValue $id
        $stats.Add($row)
    }
    if ($m.idleMs -lt 9900 -or $m.warmMs -lt 1950 -or $m.publishMs -le 0 -or $m.visibleMs -lt $m.publishMs -or
        $m.visibleMs -ge $m.publishMs+$m.warmMs -or $m.duration100ns -ne 100000000 -or
        $m.samples -ne $m.changes.Count+$m.repeated) { throw "Invalid timing $id" }
    $visible = @(Get-Gaps $m.changes)
    $submits = @(Get-Gaps $m.submits)
    $series.Add([pscustomobject]@{ id=$id; changes100ns=$m.changes -join ' '; submits100ns=$m.submits -join ' ' })
    $map = @{}
    foreach ($s in $records) { $map[$s.step] = $s }
    $row = [ordered]@{
        id=$id; openingMs=$map.opening.ms; dialogueMs=$map.dialogue.ms; chooseMs=$map.main.ms
        publishMs=$m.publishMs; visibleMs=$m.visibleMs; idleMs=$m.idleMs; warmMs=$m.warmMs
        counterMs=$m.counterMs; cpuMs=$m.cpuMs; allocatedMiB=$m.allocated/1MB; gen0=$m.gen0; gen1=$m.gen1; gen2=$m.gen2
        submitted=$m.submits.Count; publicationP95=Get-Rank $submits .95
        samples=$m.samples; repeated=$m.repeated; changedHz=$m.changes.Count/10
        p50=Get-Rank $visible .50; p95=Get-Rank $visible .95; p99=Get-Rank $visible .99; max=Get-Rank $visible 1
        over16=100*@($visible | Where-Object { $_ -gt 16.67 }).Count/$visible.Count
        over33=100*@($visible | Where-Object { $_ -gt 33.33 }).Count/$visible.Count
        uploadMiB=$m.uploaded/1MB; readbackMiB=$m.readback/1MB; rasterMs=$m.raster
        rasterPerPublicationMs=$m.raster/$m.submits.Count
        saveMs=$map.save.ms; restoreMs=$map.restore.ms; transitionMs=$map.after.ms; menuMs=$map.menu.ms
        closeMs=$map.closed.ms; localChoiceMs=$map['local-main'].ms
    }
    foreach ($key in 'ws','priv','dedicated','shared','workerWs','workerPrivate','allocated') {
        foreach ($step in 'dialogue','lines','strong','restore','after') {
            $value = $map[$step].$key
            $row["$step-$key"] = if ($null -ne $value) { $value/1MB }
        }
    }
    [pscustomobject]$row
}
$metrics | Export-Csv "$dir/runs.csv"
$stats | Export-Csv "$dir/stages.csv"
$series | Export-Csv "$dir/frames.csv"
$summary = foreach ($key in $metrics[0].PSObject.Properties.Name) {
    if ($key -eq 'id') { continue }
    $a = @($metrics | Where-Object id -like '*-A' | ForEach-Object { $_.$key })
    $b = @($metrics | Where-Object id -like '*-B' | ForEach-Object { $_.$key })
    if ($a.Count -ne 5 -or $b.Count -ne 5 -or $a -contains $null -or $b -contains $null) { continue }
    $delta = @(foreach ($i in 0..4) { $b[$i]-$a[$i] })
    $range = ($a + $b) | Measure-Object -Minimum -Maximum
    [pscustomobject]@{metric=$key;A=Get-Rank $a .5;B=Get-Rank $b .5;medianDelta=Get-Rank $delta .5
        spanA=(Get-Rank $a 1)-(Get-Rank $a .2);spanB=(Get-Rank $b 1)-(Get-Rank $b .2)
        minimum=$range.Minimum; maximum=$range.Maximum}
}
$summary | Export-Csv "$dir/summary.csv"

# Keep enough information to identify the reader and the acquisition code
# separately from the archived application. No absolute host paths in Git.
$tools = Get-ChildItem -LiteralPath $PSScriptRoot -File | Where-Object Extension -in '.txt','.cs','.ps1','.krl','.kneshader','.md' |
    Sort-Object Name | ForEach-Object {
        [pscustomobject]@{file=$_.Name; sha256=(Get-FileHash $_.FullName).Hash}
    }
$tools | Export-Csv "$dir/tools.csv"

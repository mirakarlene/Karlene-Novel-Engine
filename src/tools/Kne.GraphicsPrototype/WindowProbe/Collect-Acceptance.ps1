# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Package reduced measurements only. Never copy player projects, process
# logs, desktop captures or working directories into public evidence.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Source,[Parameter(Mandatory)][string]$Output,
    [string]$Reduced="$Source/reduced")
$ErrorActionPreference='Stop'
$root=(Resolve-Path $Source).Path
$out=(New-Item -ItemType Directory -Path $Output).FullName
$zip=[IO.Compression.ZipFile]::Open("$out/raw.zip",'Create')
function Write-Result($file,$name,[switch]$Archive) {
    $text=[IO.File]::ReadAllText($file).Replace("`r`n","`n")
    if (!$text.Trim() -or $text -match '(?i)[a-z]:[\\/]|\\\\|/users/') { throw "Invalid or local data in $file" }
    if ($Archive) {
        $entry=$zip.CreateEntry($name)
        $entry.LastWriteTime=[DateTimeOffset]::new(2000,1,1,0,0,0,[TimeSpan]::Zero)
        $stream=[IO.StreamWriter]::new($entry.Open())
        try { $stream.Write($text) } finally { $stream.Dispose() }
    } else {
        [IO.File]::WriteAllText("$out/$name",$text)
    }
}
try {
    $counts=[ordered]@{aa=20;forward=20;reverse=20;control=10;replay=15;wpfplay=5;long=3}
    foreach ($series in $counts.Keys) {
        $dir="$Reduced/$series"
        $rows=Import-Csv "$dir/runs.csv"
        if ($rows.Count -ne $counts[$series] -or ($rows.id | Select-Object -Unique).Count -ne $rows.Count) {
            throw "Incomplete $series"
        }
        Write-Result "$dir/runs.csv" "$series.csv"
        if ($series -eq 'control') {
            foreach ($id in $rows.id) { Write-Result "$dir/$id.csv" "$series/$id.csv" -Archive }
        } else {
            foreach ($file in 'intervals','actions','memory','frames','pools') {
                if ($series -eq 'wpfplay' -and $file -in 'frames','pools') { continue }
                Write-Result "$dir/$file.csv" "$series/$file.csv" -Archive
            }
        }
    }
    foreach ($series in 'forward','reverse') {
        $dir="$root/$series/report"
        if ((Import-Csv "$dir/runs.csv").Count -ne 30) { throw "Incomplete Cmotion $series" }
        foreach ($file in 'runs.csv','pairs.csv','inputs.json') {
            Write-Result "$dir/$file" "motion-$series-$file"
        }
        foreach ($file in 'sensor','frames','changes','memory','wpf') {
            Write-Result "$dir/$file.csv" "motion-$series/$file.csv" -Archive
        }
    }
    # The observer comparison is a separate experiment. Older runs do
    # not include it. Reject partial pairs rather than publish a subset.
    if (Test-Path "$root/cadence") {
        $runs = @(Import-Csv "$root/cadence/cadence.csv")
        $observations = @(Import-Csv "$root/cadence/observations.csv")
        $expected = foreach ($round in 1..5) { "$round-default"; "$round-every" }
        if (($runs.id | Sort-Object) -join ',' -ne ($expected -join ',') -or
            ($runs.id -join ',') -ne ($observations.id -join ',')) { throw 'Incomplete WGC pairs' }
        Write-Result "$root/cadence/cadence.csv" 'cadence.csv'
        Write-Result "$root/cadence/observations.csv" 'cadence/observations.csv' -Archive
    }
    Write-Result "$root/history/report/summary.tsv" 'history/summary.tsv' -Archive
    Write-Result "$root/history/history.csv" 'history.csv'
    Write-Result "$Reduced/long/memory.csv" 'long-memory.csv'
    Write-Result "$Reduced/long/pools.csv" 'long-pools.csv'
    Write-Result "$root/Recovery/summary.csv" 'recovery.csv'
    Write-Result "$root/ProjectShaders/samples.csv" 'shaders.csv'
    Write-Result "$root/Live/comparison.txt" 'live.txt'
    Write-Result "$root/trace/stalls.csv" 'gl-stalls.csv'
    foreach ($row in Import-Csv "$root/trace/stalls.csv") {
        if ($row.run -notmatch '^[12]-(normal|idle|noTier)$') { throw 'Unexpected trace' }
        Write-Result "$root/trace/$($row.run)/spans.csv" "trace/$($row.run).csv" -Archive
    }
    foreach ($file in 'statistics','pairs') { Write-Result "$Reduced/$file.csv" "$file.csv" }
} finally { $zip.Dispose() }

# SHA-256 refers to LF bytes, including in the ZIP. Git may check out
# scripts with CRLF on Windows, so normalize these before hashing too.
$src=(Resolve-Path "$PSScriptRoot/../../..").Path
$inputs=foreach ($path in '../docs/architecture/phase-6/references/1280/session.json',
    '../docs/architecture/phase-6/references/1280/scene.json','../docs/architecture/phase-5/references/Cmotion-1280/session.json',
    'tools/Kne.SceneReference/Full/*.cs.txt','tools/Kne.SceneReference/Full/*.ps1',
    'tools/Kne.GraphicsPrototype/WindowProbe/*Budget*','tools/Kne.GraphicsPrototype/WindowProbe/*Track*.cs',
    'tools/Kne.GraphicsPrototype/WindowProbe/*Cmotion*.ps1','tools/Kne.Baseline/Observe.cpp',
    'tools/Kne.GraphicsPrototype/WindowProbe/Test-History.ps1',
    'tools/Kne.GraphicsPrototype/WindowProbe/Trace-GlReplay.ps1') {
    foreach ($item in Get-Item "$src/$path" -ErrorAction Stop) {
        $data=[Text.Encoding]::UTF8.GetBytes([IO.File]::ReadAllText($item.FullName).Replace("`r`n","`n"))
        [pscustomobject]@{path=[IO.Path]::GetRelativePath($src,$item.FullName).Replace('\','/')
            sha256=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($data))}
    }
}
$inputs | Sort-Object path | Export-Csv "$out/inputs.csv"

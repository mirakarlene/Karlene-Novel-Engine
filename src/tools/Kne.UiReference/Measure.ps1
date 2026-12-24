# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Aggregate by action and process first. Keep each side of a pair and
# its raw samples. An outlier is never grounds to drop a valid run.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Source,[Parameter(Mandatory)][string]$Output)
$ErrorActionPreference='Stop'
[Threading.Thread]::CurrentThread.CurrentCulture=[cultureinfo]::InvariantCulture
$dir=(New-Item -ItemType Directory -Path $Output).FullName
$actions='idle','edit','choice','preview','inspector','pan','scroll'
$raw=[Collections.Generic.List[string]]::new()
$raw.Add('id,width,action,index,microseconds,bytes')
$results=foreach ($width in 640,1280) {
    foreach ($round in 1..5) {
        foreach ($side in 'a','b') {
            $id="$round-$side"
            $rows=@(Import-Csv "$Source/$id/$width/samples.csv")
            if ($rows.Count -ne $actions.Count*120) { throw "Incomplete $width/$id" }
            $i=0
            foreach ($action in $actions) {
                $values=foreach ($index in 0..119) {
                    $r=$rows[$i++]
                    $us=[double]$r.microseconds
                    if ($r.width -ne "$width" -or $r.action -ne $action -or $r.index -ne "$index" -or
                        !$r.microseconds -or !$r.bytes -or ![double]::IsFinite($us) -or $us -lt 0 -or [long]$r.bytes -lt 0) {
                        throw "Invalid $width/$id/$action/$index"
                    }
                    $raw.Add("$id,$width,$action,$index,$($r.microseconds),$($r.bytes)")
                    $r
                }
                $times=@($values | ForEach-Object { [double]$_.microseconds } | Sort-Object)
                $bytes=@($values | ForEach-Object { [long]$_.bytes } | Sort-Object)
                [pscustomobject]@{
                    id=$id;width=$width;action=$action;count=$times.Count
                    p50us=$times[59];p95us=$times[113];p99us=$times[118];maxUs=$times[119]
                    medianBytes=$bytes[59];totalBytes=($bytes|Measure-Object -Sum).Sum
                }
            }
        }
    }
}
$results | Export-Csv "$dir/runs.csv"
$summary=foreach ($width in 640,1280) {
    foreach ($action in $actions) {
        $group=@($results | Where-Object { $_.width -eq $width -and $_.action -eq $action })
        foreach ($metric in 'p50us','p95us','p99us','maxUs','medianBytes','totalBytes') {
            $a=@($group | Where-Object id -like '*-a' | ForEach-Object { $_.$metric })
            $b=@($group | Where-Object id -like '*-b' | ForEach-Object { $_.$metric })
            $sorted=@($a+$b | Sort-Object)
            $delta=@(0..4 | ForEach-Object { $b[$_]-$a[$_] })
            [pscustomobject]@{
                width=$width;action=$action;metric=$metric
                a=($a|Sort-Object)[2];b=($b|Sort-Object)[2];min=$sorted[0];max=$sorted[-1]
                span=$sorted[-1]-$sorted[0];pairedMedian=($delta|Sort-Object)[2];differences=$delta -join ' '
            }
        }
    }
}
$summary | Export-Csv "$dir/summary.csv"
$stream=[IO.File]::Create("$dir/samples.csv.gz")
try {
    $zip=[IO.Compression.GZipStream]::new($stream,[IO.Compression.CompressionLevel]::Optimal)
    try { $zip.Write([Text.Encoding]::UTF8.GetBytes(($raw -join "`n")+"`n")) } finally { $zip.Dispose() }
} finally { $stream.Dispose() }

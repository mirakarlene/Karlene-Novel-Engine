# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output,[Parameter(Mandatory)][string]$Revision,
    [string]$Source="$PSScriptRoot/../../..",[string]$Previous)
$ErrorActionPreference='Stop'
[Threading.Thread]::CurrentThread.CurrentCulture=[Globalization.CultureInfo]::InvariantCulture
$root=(New-Item -ItemType Directory -Path $Output).FullName
if ($Previous) { $Previous=(Resolve-Path $Previous).Path }
Push-Location $Source
try {
    # Use the stage 0 harness for comparable launch points only. Motion
    # intervals use Test-Cmotion, with the same sensor on all three paths.
    $driver="tools/Kne.Baseline/bin/Release/net11.0-windows/Kne.Baseline.exe"
    $dirs=[Collections.Generic.List[string]]::new()
    foreach ($row in 'A export,vm','B export,vm','C export,vm,scene,frame','D vm,scene','E export','Cmotion export,vm,scene') {
        $id,$roles=$row.Split(' ')
        # Only reuse a complete fixture from the same build. The report
        # checks markers, unique run ids, source hashes and IPC pairs.
        if ($Previous -and (Test-Path "$Previous/$id/data")) {
            $done=@(Get-ChildItem "$Previous/$id/data/*/done" -File)
            if ($done.Count -eq 10*$roles.Split(',').Length) {
                $dirs.Add((Resolve-Path "$Previous/$id").Path)
                continue
            }
        }
        & $driver "$root/$id" $id $roles 5 0
        if ($LASTEXITCODE) { throw "History $id" }
        $dirs.Add("$root/$id")
    }
    dotnet run --file tools/Kne.Baseline/Report.cs -- $Revision "$root/report" @dirs
    if ($LASTEXITCODE) { throw "History report" }
    $docs='../docs/architecture'
    $values=@{}
    # Keep one-to-one route identities. A changed fixture invalidates
    # the comparison even if its human-readable name stayed the same.
    $current=Import-Csv "$root/report/runs.tsv" -Delimiter "`t"
    if ($current.Count -ne 140) { throw 'Expected 14 routes with five first/repeat pairs each' }
    foreach ($file in 'performance','net11/after','report') {
        $dir=if ($file -eq 'report') { "$root/report" } else { "$docs/$file" }
        $reference=@{}
        foreach ($run in Import-Csv "$dir/runs.tsv" -Delimiter "`t") { $reference[$run.run]=$run.fixtureSHA256 }
        foreach ($run in $current) {
            if ($reference[$run.run] -ne $run.fixtureSHA256) { throw "Fixture mismatch $file $($run.run)" }
        }
        foreach ($r in Import-Csv "$dir/summary.tsv" -Delimiter "`t") {
            if ($r.phase -notin 'latency','line','menu','preview','effect','startupLog','project','script' -or
                $r.fixture -notin 'A','B','C','D','E','Cmotion') { continue }
            $key=$r.fixture,$r.role,$r.cache,$r.phase,$r.metric,$r.unit -join '/'
            if (!$values.ContainsKey($key)) { $values[$key]=@{} }
            $values[$key][$file]=$r
        }
    }
    $table=foreach ($key in $values.Keys | Sort-Object) {
        $v=$values[$key]
        $a=$v.performance
        $b=$v['net11/after']
        $c=$v.report
        [pscustomobject]@{scope=$key;net10=$a.median;net11=$b.median;current=$c.median;count=$c.n
            delta10=if ($a -and $c) { [math]::Round([double]$c.median-[double]$a.median,4) }
            delta11=if ($b -and $c) { [math]::Round([double]$c.median-[double]$b.median,4) }}
    }
    $table | Export-Csv "$root/history.csv"
} finally { Pop-Location }

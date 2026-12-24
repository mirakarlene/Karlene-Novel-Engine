# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Run in PowerShell 7 after the clients and all reducers have exited.
# Include relative timestamps and synthetic data only. Keep the TRX, process
# IDs, captures and full console logs on the machine that ran the tests.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Source,[Parameter(Mandatory)][string]$Output)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
[Threading.Thread]::CurrentThread.CurrentCulture=[cultureinfo]::InvariantCulture
$src=(Resolve-Path $Source).Path
$out=(New-Item -ItemType Directory $Output).FullName
$raw=(New-Item -ItemType Directory "$out/intervals").FullName
function Copy-Table($from,$to,[int]$count=0) {
    $file=Join-Path $src $from
    if ($count -and @(Import-Csv $file).Count -ne $count) { throw "Incomplete $from" }
    Copy-Item -LiteralPath $file -Destination $to
}
foreach ($series in 'aa','forward','reverse','long') {
    $count=if ($series -eq 'long') { 3 } else { 20 }
    Copy-Table "report/$series/runs.csv" "$out/$series.csv" $count
    foreach ($field in 'frames','intervals','actions','memory','pools') {
        Copy-Table "report/$series/$field.csv" "$raw/$series-$field.csv"
    }
    if ($series -ne 'long' -and (Get-Content "$src/report/$series/capture.txt") -ne 'every-update') {
        throw "Unexpected capture interval $series"
    }
    if ($series -eq 'long') { continue }
    $continuation = "$src/repeat-$series"
    if (Test-Path "$continuation/order.txt") {
        # A discontinuity rejects the entire group. Retain the rejected
        # sensor input separately, relative to its own first observation.
        $first=[int]((Get-Content "$continuation/order.txt" -First 1).Split(' ')[0])
        foreach ($file in Get-ChildItem "$src/b$series/$first/*/display.csv") {
            $points=Import-Csv $file.FullName
            $origin=[long]$points[0].time100ns
            $points | Select-Object @{n='offset100ns';e={[long]$_.time100ns-$origin}},hash,red |
                Export-Csv "$raw/rejected-$series-$first-$($file.Directory.Name).csv"
        }
    }
    # Match the reducer's whole-round replacement and verify the actual
    # renderer for every live run, including the fallback after failed Vulkan.
    foreach ($round in 1..5) {
        $base=if (Test-Path "$continuation/$round") { $continuation } else { "$src/b$series" }
        foreach ($api in 'vk','gl','reserve') {
            $d=Get-Content "$base/$round/$api/budget.json" -Raw | ConvertFrom-Json
            if (!$d.live -or !$d.lidara -or !$d.Balanced -or $d.mode -ne $api -or
                $d.seconds -ne 10 -or $d.motionHits -le 0 -or
                ($d.memory[0].layout | ConvertTo-Json -Compress) -ne ($d.memory[1].layout | ConvertTo-Json -Compress)) {
                throw "Unexpected live run $series/$round/$api"
            }
        }
        # The WPF reducer saves changes. Keep unchanged observations too.
        $points=Import-Csv "$base/$round/wpf/display.csv"
        $origin=[long]$points[0].time100ns
        $points | Select-Object @{n='offset100ns';e={[long]$_.time100ns-$origin}},hash,red |
            Export-Csv "$raw/$series-$round-wpf.csv"
    }
    foreach ($row in Import-Csv "$src/report/$series/intervals.csv") {
        $previous=-1L
        foreach ($value in $row.samples100ns.Split(' ',[StringSplitOptions]::RemoveEmptyEntries)) {
            if ([long]$value -le $previous) { throw "Non-monotone capture $series $($row.id)" }
            $previous=[long]$value
        }
    }
}
Copy-Table 'report/statistics.csv' "$out/statistics.csv"
Copy-Table 'report/pairs.csv' "$out/pairs.csv"
Copy-Table 'ui-pairs/ui-pairs.csv' "$out/ui-pairs.csv" 84
Copy-Table 'ui-pairs/tree.csv' "$raw/tree.csv" 300
$startup=Import-Csv "$src/jit/startup.csv"
if ($startup.Count -ne 200) { throw 'Incomplete JIT samples' }
# Early reports used the local decimal separator. There are no thousands
# separators in these Stopwatch samples. Keep all decimal places.
foreach ($row in $startup) {
    foreach ($field in 'submitMs','paintMs','jitMs') {
        if ($row.$field -notmatch '^\d+([.,]\d+)?$') { throw "Invalid $field" }
        $row.$field=$row.$field.Replace(',','.')
    }
}
$startup | Export-Csv "$out/startup.csv"
foreach ($series in 'paired','pairedBack') {
    foreach ($arm in 'legacy','lidara') {
        Copy-Table "$series/report/$arm/runs.csv" "$out/$series-$arm.csv" 15
        foreach ($field in 'frames','intervals','actions','memory','pools') {
            Copy-Table "$series/report/$arm/$field.csv" "$raw/$series-$arm-$field.csv"
        }
    }
}
# Record all WGC samples including unchanged hashes. Check strict ordering
# within the measured motion. Never discard an individual slow interval.
foreach ($series in 'default','every','everyBack','defaultBack') {
    $root="motion-$series"
    Copy-Table "$root/report/inputs.json" "$raw/$root-inputs.json"
    Copy-Table "$root/report/runs.csv" "$out/$root.csv" 30
    foreach ($field in 'sensor','frames','changes','memory','wpf','pairs') {
        Copy-Table "$root/report/$field.csv" "$raw/$root-$field.csv"
    }
    $points=foreach ($line in Get-Content "$src/$root/order.txt") {
        $round,$api,$mode=$line.Split(' ')
        $path="$src/$root/$round/$mode-$api"
        if ((Test-Path "$path/interval.txt") -ne $series.StartsWith('every')) { throw "WGC $series $line" }
        $ticks=@(Import-Csv "$path/display.csv")
        $origin=[long]$ticks[0].time100ns
        $prev=0L
        foreach ($t in $ticks) {
            $at=[long]$t.time100ns
            if ($at -le $prev) { throw "Non-monotone WGC $series $line" }
            $prev=$at
        }
        [pscustomobject]@{round=$round;api=$api;mode=$mode;offsets100ns=($ticks | ForEach-Object { [long]$_.time100ns-$origin }) -join ' ';hash=$ticks.hash -join ' '}
    }
    $points | Export-Csv "$raw/$root-observations.csv"
}
foreach ($api in 'vk','gl') {
    Copy-Table "motion-default/1/first-$api/skia.csv" "$out/skia-$api.csv" 24
}
$marks=foreach ($api in 'vk','gl','reserve') {
    Copy-Table "stamp/1/$api/stamps.csv" "$raw/stamp-$api.csv"
    Import-Csv "$src/stamp/1/$api/stamp-summary.csv"
    $d=Get-Content "$src/long/1/$api/budget.json" -Raw | ConvertFrom-Json
    if (!$d.lidara -or !$d.Balanced -or $d.seconds -ne 90) { throw "Incomplete long $api" }
    $d.memory | Select-Object point,handles,ws,priv,allocated,gen0,gen1,gen2,@{n='measured';e={$_.layout.Measured}},
        @{n='arranged';e={$_.layout.Arranged}},@{n='commands';e={$_.layout.Commands}} | Export-Csv "$out/long-$api.csv"
}
$marks | Export-Csv "$out/stamps.csv"
Copy-Table 'memory/windows.csv' "$out/windows.csv" 14
Copy-Table 'memory/timing.csv' "$out/timing.csv" 18
Copy-Table 'Recovery/summary.csv' "$out/recovery.csv" 56
Copy-Table 'reopen/summary.csv' "$out/reopen.csv" 4
Copy-Table 'isolated.json' "$out/packages.json"
# Read direct references after restore, including imports and conditions.
# Paths in NuGet's assets file are machine-specific. Keep only solution
# paths and target frameworks, and reject references outside the solution.
$checkout=(Resolve-Path "$src/src").Path
[xml]$solution=Get-Content "$checkout/KNE.slnx" -Raw
$projects=$solution.SelectNodes('//Project').Path
$edges=foreach ($project in $projects) {
    $assets=Get-Content "$(Split-Path "$checkout/$project")/obj/project.assets.json" -Raw | ConvertFrom-Json -AsHashtable
    foreach ($tfm in $assets.project.restore.frameworks.Values) {
        $targets=@($tfm.projectReferences.Keys | ForEach-Object {
            $relative=[IO.Path]::GetRelativePath($checkout,$_).Replace('\','/')
            if ($relative -notin $projects) { throw "Unknown dependency of $project" }
            $relative
        })
        if (!$targets.Count) { $targets=@('-') }
        foreach ($target in $targets) {
            if ($project.StartsWith('Lidara.UI/') -and $target -ne '-' -and !$target.StartsWith('Lidara.UI/')) {
                throw "Unexpected host dependency of $project"
            }
            [pscustomobject]@{project=$project;framework=$tfm.framework;dependency=$target}
        }
    }
}
$edges | Sort-Object project,framework,dependency | Export-Csv "$out/dependencies.csv"
Copy-Table 'micro/summary.csv' "$out/wpf-layout.csv"
Copy-Table 'micro/samples.csv.gz' "$raw/wpf-layout.csv.gz"
Copy-Table 'micro/runs.csv' "$raw/wpf-layout.csv"
$editor=foreach ($i in 1..5) {
    foreach ($size in 640,1280) {
        $file="editor$i/layout-$size.csv"
        Copy-Table $file "$raw/editor-$i-$size.csv" 480
        foreach ($case in Import-Csv "$src/$file" | Group-Object case) {
            if ($case.Count -ne 120) { throw "Unexpected sample count $file" }
            $v=@($case.Group.us | ForEach-Object { [double]$_ } | Sort-Object)
            $bytes=@($case.Group.bytes | ForEach-Object { [long]$_ } | Sort-Object)
            [pscustomobject]@{run=$i;size=$size;action=$case.Name;p50us=$v[59];p95us=$v[113];p99us=$v[118];maxUs=$v[119];bytes=$bytes[59]}
        }
    }
}
$editor | Export-Csv "$out/editor.csv"
$restores=foreach ($api in 'vk','gl','auto','reserve') {
    $path="$src/live/$api"
    $d=Get-Content "$path/live.json" -Raw | ConvertFrom-Json
    $control=Get-Content "$src/live/ui-$api/transport.json" -Raw | ConvertFrom-Json
    if (!$d.Balanced -or !$control.workerExited -or !$control.clientExited -or
        $control.commands -ne 36 -or $control.workerCount -ne 2) { throw "Session $api" }
    foreach ($repair in $d.repairs) {
        if ($repair.visibleMs -le $repair.attachMs) { throw "Missing repair $api" }
        [pscustomobject]@{route=$api;attachMs=$repair.attachMs;visibleMs=$repair.visibleMs}
    }
    Copy-Table "live/ui-$api/pages/controls.csv" "$raw/controls-$api.csv" 42
    Copy-Table "live/ui-$api/pages/diff.csv" "$raw/diff-$api.csv"
    Copy-Table "ui/$api/diff.csv" "$raw/dialogue-$api.csv"
}
$restores | Export-Csv "$out/restore.csv"
foreach ($id in 'framework_dependent','self_contained','single_file','msix','portable') {
    Copy-Table "exports/$id.json" "$raw/export-$id.json"
}
$tests=foreach ($profile in 'ci','gpu') {
    $suite=@(Get-ChildItem "$src/$profile/*.trx")
    if ($suite.Count -ne 6) { throw "Missing projects in $profile" }
    foreach ($file in $suite) {
        # Parallel test projects can add a literal [1] suffix to TRX names.
        [xml]$run=Get-Content -LiteralPath $file.FullName -Raw
        $rows=@($run.TestRun.Results.UnitTestResult)
        $passed=@($rows | Where-Object outcome -eq 'Passed').Count
        $skip=@($rows | Where-Object outcome -eq 'NotExecuted').Count
        if (!$passed -or $rows.Count -ne $passed+$skip -or $rows.Count -ne $run.TestRun.ResultSummary.Counters.total) { throw $profile }
        [pscustomobject]@{profile=$profile;project=[IO.Path]::GetFileName($run.TestRun.TestDefinitions.UnitTest[0].storage)
            passed=$passed;skipped=$skip}
    }
}
$tests | Sort-Object profile,project | Export-Csv "$out/tests.csv"
[IO.Compression.ZipFile]::CreateFromDirectory($raw,"$out/intervals.zip")
# The versioned tables use LF so that their hashes survive a Git archive.
$files=Get-ChildItem $out -File | Sort-Object Name
foreach ($file in $files) {
    if ($file.Extension -in '.csv','.json') {
        $content=[IO.File]::ReadAllText($file.FullName).Replace("`r`n","`n")
        [IO.File]::WriteAllText($file.FullName,$content,[Text.UTF8Encoding]::new($false))
    }
}
$files | ForEach-Object { "$((Get-FileHash $_.FullName).Hash)  $($_.Name)" } |
    Set-Content "$out/SHA256SUMS.txt"

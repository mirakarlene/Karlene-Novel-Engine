# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# The output is always a new directory. Never refresh the reference tree
# during replay. Review the staged results before replacing any baseline.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Source,[Parameter(Mandatory)][string]$Inspection,[Parameter(Mandatory)][string]$Trx,
      [Parameter(Mandatory)][string]$Micro,
      [Parameter(Mandatory)][string]$Live,[Parameter(Mandatory)][string]$Empty,
      [Parameter(Mandatory)][string]$Wpf,[Parameter(Mandatory)][string]$Output,
      [string[]]$RejectedWpf=@(),[string[]]$RejectedGpu=@())
$ErrorActionPreference='Stop'
$root=(New-Item -ItemType Directory -Path $Output).FullName
$src=(Resolve-Path "$PSScriptRoot/../..").Path
$base=Get-Content "$Source/environment.json" -Raw | ConvertFrom-Json
$old=(Get-Content "$Wpf/sha.txt" -Raw).Trim()
if ($base.schema -ne 1 -or $old -notmatch '^[a-f0-9]{40}$') { throw 'Unknown baseline' }

function Get-Digest([string]$file) {
    if ($file -match '\.(png|gz)$') { return (Get-FileHash -LiteralPath $file).Hash }
    $lf=[IO.File]::ReadAllText((Resolve-Path -LiteralPath $file).Path).Replace("`r`n","`n")
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($lf)))
}
function Save-Gzip($from,$to) {
    $stream=[IO.File]::OpenRead((Resolve-Path $from).Path)
    try {
        $dst=[IO.File]::Create($to)
        try {
            $zip=[IO.Compression.GZipStream]::new($dst,[IO.Compression.CompressionLevel]::Optimal)
            try { $stream.CopyTo($zip) } finally { $zip.Dispose() }
        } finally { $dst.Dispose() }
    } finally { $stream.Dispose() }
}

# Check behavior before hashing. Never bless two similarly broken runs.
dotnet run --file "$PSScriptRoot/Replay.cs" -- "$Source/a" "$Source/b"
if ($LASTEXITCODE) { throw 'Reference mismatch' }
$inputs=[ordered]@{}
foreach ($file in 'KNE.Tests/Compatibility/SHA256SUMS','KNE.Tests/TempProject.cs',
    'KNE.Tests/ChoicePresentationTests.cs','KNE.Tests/TextInputPresentationTests.cs',
    '../docs/architecture/phase-6/references/1280/session.json',
    '../docs/architecture/phase-6/references/960/session.json',
    'tools/Kne.SceneReference/Full/FullCapture.cs.txt','tools/Kne.SceneReference/Full/Observation.cs.txt',
    'tools/Kne.SceneReference/Full/main.krl','tools/Kne.SceneReference/Full/lines.kneshader',
    'tools/Kne.GraphicsPrototype/WindowProbe/Test-Budget.ps1',
    'tools/Kne.GraphicsPrototype/WindowProbe/Measure-Budget.ps1',
    'tools/Kne.GraphicsPrototype/WindowProbe/Compare-Budget.ps1',
    'tools/Kne.GraphicsPrototype/WindowProbe/DeviceCosts.cs') {
    $inputs[$file]=Get-Digest "$src/$file"
}
foreach ($file in 'main.krl','lines.kneshader') {
    if ($inputs["tools/Kne.SceneReference/Full/$file"] -ne (Get-Digest "$Wpf/input/$file")) { throw $file }
}
foreach ($file in 'sample.json','Inspect.cs.txt','ReadPeers.ps1','Capture.cs.txt','Replay.cs','Run.ps1','Measure.ps1','Measure-Empty.ps1','Collect.ps1','Verify.ps1') {
    $inputs["tools/Kne.UiReference/$file"]=Get-Digest "$PSScriptRoot/$file"
}
if ($inputs['tools/Kne.UiReference/Capture.cs.txt'] -ne $base.probe) { throw 'Capture code changed' }
$refs=New-Item -ItemType Directory "$root/references"
$both=foreach ($width in 1280,640) {
    $folder=New-Item -ItemType Directory "$refs/$width"
    $events=@(Get-Content "$Source/a/$width/events.jsonl" | ForEach-Object { $_ | ConvertFrom-Json })
    foreach ($name in @('events.jsonl')+$events.image) {
        $a=Get-Digest "$Source/a/$width/$name"
        $b=Get-Digest "$Source/b/$width/$name"
        if ($a -ne $b) { throw "Non-repeatable file $width/$name" }
        Copy-Item -LiteralPath "$Source/a/$width/$name" -Destination $folder
        [pscustomobject]@{file="$width/$name";first=$a;second=$b}
    }
}
$other=New-Item -ItemType Directory "$refs/inspection"
$details=foreach ($w in 1280,640) {
    $items=@(Get-Content "$Inspection/a/$w/events.jsonl" | ForEach-Object { $_ | ConvertFrom-Json })
    "$w/events.jsonl"
    foreach ($row in $items) {
        if ($row.image -notmatch '^[0-9]{2}-[a-z]+\.png$') { throw 'Unexpected image path' }
        "$w/$($row.image)"
    }
}
foreach ($name in @('graph.json')+$details) {
    $a=Get-Digest "$Inspection/a/$name"
    $b=Get-Digest "$Inspection/b/$name"
    if ($a -ne $b) { throw "Non-repeatable inspection $name" }
    [void][IO.Directory]::CreateDirectory((Split-Path "$other/$name"))
    Copy-Item -LiteralPath "$Inspection/a/$name" -Destination "$other/$name"
    $both += [pscustomobject]@{file="inspection/$name";first=$a;second=$b}
}
$both | Export-Csv "$root/recordings.csv"
dotnet run --file "$PSScriptRoot/Replay.cs" -- "$refs"
if ($LASTEXITCODE) { throw 'Inspection mismatch' }
[xml]$result=Get-Content -LiteralPath $Trx -Raw
$cases=@($result.TestRun.Results.UnitTestResult)
if (!$cases.Count -or @($cases | Where-Object outcome -ne 'Passed').Count) { throw 'Incomplete WPF tests' }
$cases | Select-Object testName,outcome | Sort-Object testName | Export-Csv "$root/tests.csv"
$cost=New-Item -ItemType Directory "$root/micro"
foreach ($file in 'runs.csv','summary.csv','samples.csv.gz') { Copy-Item "$Micro/$file" $cost }
$counts=foreach ($i in 1..5) {
    foreach ($side in 'a','b') {
        foreach ($w in 1280,640) {
            $lines=@(Get-Content "$Source/$i-$side/$w/counters.csv")
            if ($lines.Count -ne 7) { throw "Missing counters $w/$i-$side" }
            foreach ($line in $lines) { "$i-$side,$line" }
        }
    }
}
@('id,width,action,layoutUpdated,gen0,gen1,gen2')+$counts | Set-Content "$cost/counters.csv"
Copy-Item "$Empty/empty.csv" $root
$target=New-Item -ItemType Directory "$root/live"
foreach ($series in 'aa','forward','reverse') {
    $folder=New-Item -ItemType Directory "$target/$series"
    $data="$Live/$series"
    if ((Get-Content "$data/capture.txt" -Raw).Trim() -ne 'every-update' -or
        @(Import-Csv "$data/runs.csv").Count -ne 20) { throw "Incomplete series $series" }
    foreach ($file in 'capture.txt','runs.csv','actions.csv','memory.csv','pools.csv') {
        Copy-Item "$data/$file" $folder
    }
    foreach ($file in 'frames.csv','intervals.csv') { Save-Gzip "$data/$file" "$folder/$file.gz" }
}
foreach ($file in 'pairs.csv','statistics.csv') { Copy-Item "$Live/$file" $target }
# Retain a rejected sensor trace without desktop pixels or absolute timestamps.
$i=0
foreach ($trace in $RejectedWpf) {
    $i++
    $t=@(Import-Csv $trace | ForEach-Object { [long]$_.time100ns })
    $deltas=for ($j=1;$j -lt $t.Count;$j++) { $t[$j]-$t[$j-1] }
    $deltas -join ' ' | Set-Content "$target/rejected-wpf-$i.txt"
}
$i=0
foreach ($trace in $RejectedGpu) {
    $i++
    $data=Get-Content "$trace/budget.json" -Raw | ConvertFrom-Json
    $t=@(Import-Csv "$trace/display.csv" | ForEach-Object { [long]$_.time100ns } |
        Where-Object { $_ -ge $data.start -and $_ -lt $data.end })
    $deltas=for ($j=1;$j -lt $t.Count;$j++) { $t[$j]-$t[$j-1] }
    $deltas -join ' ' | Set-Content "$target/rejected-gpu-$i.txt"
}
$files=[ordered]@{}
foreach ($file in Get-ChildItem $root -File -Recurse | Sort-Object FullName) {
    $files[[IO.Path]::GetRelativePath($root,$file.FullName).Replace('\','/')]=Get-Digest $file.FullName
}
[ordered]@{
    schema=1
    environment=$base
    liveWpf=$old
    projectionDpi=96
    playerCanvas=@(1280,720)
    inputs=$inputs
    files=$files
} | ConvertTo-Json -Depth 6 | Set-Content "$root/manifest.json"

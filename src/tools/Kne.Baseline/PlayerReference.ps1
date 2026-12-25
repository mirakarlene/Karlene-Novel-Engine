# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.4
# Build the small evidence package, or replay a checked-in package without WPF.
[CmdletBinding(DefaultParameterSetName='Verify')]
param([Parameter(Mandatory)][string]$Package,
      [Parameter(Mandatory,ParameterSetName='Record')][string]$Series,
      [Parameter(Mandatory,ParameterSetName='Record')][string]$Control,
      [Parameter(Mandatory,ParameterSetName='Record')][string]$Ui,
      [Parameter(Mandatory,ParameterSetName='Record')][string]$Tests,
      [Parameter(Mandatory,ParameterSetName='Verify')][string]$Output)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
$src=(Resolve-Path "$PSScriptRoot/../..").Path
$docs="$src/../docs/architecture"
$files='machine.json','ui.json','records.csv','sessions.json','tests.csv','raw.zip','bounds.csv','pairs.csv','runs.tsv',
       'control.zip','control.csv'
function Get-RecordHash($file) {
    if ($file -match '\.(zip|png)$') { return (Get-FileHash -LiteralPath $file).Hash }
    $lf=[IO.File]::ReadAllText($file).Replace("`r`n","`n")
    return [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($lf)))
}
function Test-RecordHash($file,$expected) {
    if ((Get-RecordHash $file) -cne $expected) { throw "Checksum mismatch: $file" }
}

if ($PSCmdlet.ParameterSetName -eq 'Record') {
    $package=(New-Item -ItemType Directory $Package).FullName
    $report=(Resolve-Path "$Series/report").Path
    $ui=(Resolve-Path $Ui).Path
    $revision=(Get-Content "$Series/machine.json" -Raw | ConvertFrom-Json).revision
    if ((Get-Content "$report/revision.txt") -cne $revision -or (Get-Content "$Control/report/revision.txt") -cne $revision -or
        (Get-Content "$ui/environment.json" -Raw | ConvertFrom-Json).revision -cne $revision) { throw 'Mixed revisions' }
    Copy-Item "$Series/machine.json","$report/raw.zip","$report/runs.tsv" $package
    Copy-Item "$ui/environment.json" "$package/ui.json"
    # Two independent recordings must match each other and the existing WPF
    # references. Reuse the original PNGs rather than checking in another copy.
    dotnet run --file "$src/tools/Kne.UiReference/Replay.cs" -- "$ui/a" "$ui/b"
    $records=foreach ($row in Import-Csv "$docs/phase-7/recordings.csv") {
        if ($row.file -like 'inspection/*') { continue }
        $first=Get-RecordHash "$ui/a/$($row.file)"
        $second=Get-RecordHash "$ui/b/$($row.file)"
        if ($first -cne $row.first -or $second -cne $row.second) { throw "WPF drift: $($row.file)" }
        [pscustomobject]@{file=$row.file;first=$first;second=$second}
    }
    $records | Export-Csv "$package/records.csv"
    Copy-Item "$src/KNE.Tests/Phase3/Routes.json" "$package/sessions.json"
    # Keep only test identities and outcomes, excluding user paths and TRX attachments.
    [xml]$trx=Get-Content -LiteralPath $Tests -Raw
    $results=$trx.TestRun.Results.UnitTestResult
    if (!$results.Count -or [int]$trx.TestRun.ResultSummary.Counters.failed -ne 0 -or
        $results.Count -ne [int]$trx.TestRun.ResultSummary.Counters.total) { throw 'Test suite failed or missing' }
    foreach ($case in 'MenuChoiceInputHistoryAndRestart','RecordedWorker','B_TimedChoiceInputAndGraph',
        'IncompleteInventoryAndWorkerViewsRequireWpfBeforeActivation','ScreenFailureResumesConfirmedStateWithoutAnotherTurn') {
        if (!$results.Where({ $_.testName -like "*.$case*" -and $_.outcome -eq 'Passed' }).Count) {
            throw "Missing passing case: $case"
        }
    }
    $results | Sort-Object testName | Select-Object testName,outcome | Export-Csv "$package/tests.csv"
    $measure="$package-main"
    & "$PSScriptRoot/Measure-PlayerReference.ps1" -Report $report -Output $measure
    Copy-Item "$measure/bounds.csv","$measure/pairs.csv" $package
    # Keep the second series independent. Never replace the slower half of a pair.
    $repeat="$package-control"
    & "$PSScriptRoot/Measure-PlayerReference.ps1" -Report "$Control/report" -Output $repeat -MotionControl
    Copy-Item "$Control/report/raw.zip" "$package/control.zip"
    Copy-Item "$repeat/pairs.csv" "$package/control.csv"
    $files | ForEach-Object { "$(Get-RecordHash "$package/$_")  $_" } | Set-Content "$package/SHA256SUMS"
    return
}

$package=(Resolve-Path $Package).Path
$lines=@(Get-Content "$package/SHA256SUMS")
if ($lines.Count -ne $files.Count) { throw 'Manifest length' }
foreach ($name in $files) {
    $line=@($lines.Where({ $_.EndsWith("  $name",[StringComparison]::Ordinal) }))
    if ($line.Count -ne 1) { throw "Manifest entry: $name" }
    Test-RecordHash "$package/$name" $line[0].Split(' ')[0]
}
$machine=Get-Content "$package/machine.json" -Raw | ConvertFrom-Json
if ($machine.pairs -ne 5 -or $machine.revision -cnotmatch '^[a-f0-9]{40}$') { throw 'Machine metadata' }
Test-RecordHash "$src/KNE.Tests/Compatibility/SHA256SUMS" $machine.manifest
Test-RecordHash "$src/KNE.Tests/Phase3/Routes.json" (Get-RecordHash "$package/sessions.json")
$records=Import-Csv "$package/records.csv"
if (($records.file | Sort-Object -Unique).Count -ne 54) { throw 'Expected two event streams and 52 images' }
foreach ($row in $records) {
    if ($row.file -cnotmatch '^(640|1280)/(events\.jsonl|[0-9]{2}-[a-z-]+\.png)$' -or $row.first -cne $row.second) {
        throw 'Invalid pair'
    }
    Test-RecordHash "$docs/phase-7/references/$($row.file)" $row.first
}
# Report.cs pairs actual request IDs with worker PIDs and rejects a missing
# display transition. Never infer a successful run from the summary alone.
$out=(New-Item -ItemType Directory $Output).FullName
[IO.Compression.ZipFile]::ExtractToDirectory("$package/raw.zip","$out/source")
dotnet run --file "$PSScriptRoot/Report.cs" -- $machine.revision "$out/report" "$out/source"
& "$PSScriptRoot/Measure-PlayerReference.ps1" -Report "$out/report" -Output "$out/measure"
Test-RecordHash "$out/report/runs.tsv" (Get-RecordHash "$package/runs.tsv")
foreach ($name in 'pairs.csv','bounds.csv') {
    Test-RecordHash "$out/measure/$name" (Get-RecordHash "$package/$name")
}
[IO.Compression.ZipFile]::ExtractToDirectory("$package/control.zip","$out/control")
Test-RecordHash "$out/control/Cmotion.sha256" (Get-RecordHash "$out/source/Cmotion.sha256")
dotnet run --file "$PSScriptRoot/Report.cs" -- $machine.revision "$out/control-report" "$out/control"
& "$PSScriptRoot/Measure-PlayerReference.ps1" -Report "$out/control-report" -Output "$out/control-measure" -MotionControl
Test-RecordHash "$out/control-measure/pairs.csv" (Get-RecordHash "$package/control.csv")
dotnet run --file "$src/tools/Kne.UiReference/Replay.cs" -- "$docs/phase-7/references"
Write-Output 'Verified WPF recordings, inputs, runs and A/A bounds'

# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.4
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Source, [Parameter(Mandatory)][string]$Output)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$target = (New-Item $Output -ItemType Directory).FullName
$raw = (New-Item "$target/tests" -ItemType Directory).FullName
# Restrict collection to the acceptance runs. TRX also contains user names,
# local paths and captured standard output that must stay on the test machine.
foreach ($suite in 'ci','gpu','regular','rollback','pump','recovery','player','preview','export',
                   'repeat','sound1','sound2','sound3','timing','cadence','export-repeat','final') {
    $reports = @(Get-ChildItem -LiteralPath "$Source/$suite" -File -Filter '*.trx')
    if (!$reports.Count) { throw "Missing TRX in $suite" }
    foreach ($file in $reports) {
        $run = ([xml][IO.File]::ReadAllText($file.FullName)).TestRun
        $counts = $run.ResultSummary.Counters
        $cases = @($run.Results.UnitTestResult)
        # A failed assertion is evidence. Preserve it alongside every retry,
        # but reject aborted runs and truncated reports.
        if ($run.ResultSummary.outcome -notin 'Completed','Passed','Failed' -or
            !$cases.Count -or $cases.Count -ne [int]$counts.total -or
            $cases.Where({$_.outcome -eq 'Failed'}).Count -ne [int]$counts.failed -or
            $cases.Where({$_.outcome -eq 'Passed'}).Count -ne [int]$counts.passed -or
            $cases.Where({$_.outcome -notin 'Passed','NotExecuted','Failed'}).Count) { throw "Incomplete run in $suite" }
        $assemblies = @($run.TestDefinitions.UnitTest.TestMethod.codeBase | Sort-Object -Unique)
        if ($assemblies.Count -ne 1) { throw "Mixed assemblies in $suite" }
        $assembly = [IO.Path]::GetFileNameWithoutExtension($assemblies[0])
        $cases | Sort-Object testName,outcome | Select-Object testName,outcome,
            @{n='ticks';e={ if ($_.HasAttribute('duration')) { [TimeSpan]::Parse($_.duration).Ticks } }} |
            Export-Csv "$raw/$suite-$assembly.csv" -NoClobber -NoTypeInformation
    }
}
[IO.Compression.ZipFile]::CreateFromDirectory($raw,"$target/tests.zip")
(Get-FileHash "$target/tests.zip").Hash | Set-Content "$target/tests.sha256" -Encoding ascii
& "$PSScriptRoot/Replay-PlayerTests.ps1" -Package $target -Output "$target/report"

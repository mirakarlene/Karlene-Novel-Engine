# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Run from src with a fresh output directory. Both commits must include the phase 3.0 fixtures.
param(
    [Parameter(Mandatory)][string] $Output,
    [string] $Baseline = 'e3734fa',
    [string] $Candidate = 'HEAD'
)
$ErrorActionPreference = 'Stop'
if (!(Test-Path 'KNE.slnx') -or (Test-Path -LiteralPath $Output)) {
    throw 'Run from src and use a new directory for the two archives and exchange files.'
}
$root = (New-Item -ItemType Directory -Path $Output).FullName
foreach ($role in 'baseline', 'candidate') {
    $revision = if ($role -eq 'baseline') { $Baseline } else { $Candidate }
    $commit = git rev-parse --verify --end-of-options "$revision^{commit}"
    if ($LASTEXITCODE) { throw "Unknown revision $revision" }
    Write-Output "$role $commit"
    git -C .. archive --format=zip "--output=$root/$role.zip" $commit src LICENSE LICENSE-EXCEPTION
    if ($LASTEXITCODE) { throw "Archive failed for $commit" }
    [IO.Compression.ZipFile]::ExtractToDirectory("$root/$role.zip", "$root/$role")
    Copy-Item -LiteralPath "$PSScriptRoot/SlotExchangeTests.cs.txt" -Destination "$root/$role/src/KNE.Tests/Phase3/SlotExchangeTests.cs"
    Push-Location "$root/$role/src"
    try {
        dotnet build KNE.Tests/KNE.Tests.csproj -c Release
        if ($LASTEXITCODE) { throw "Build failed for $commit" }
    } finally { Pop-Location }
}

$priorRoot = $env:KNE_EXCHANGE_ROOT
$priorStep = $env:KNE_EXCHANGE_STEP
$priorCompare = $env:KNE_EXCHANGE_COMPARE
try {
    foreach ($writer in 'baseline', 'candidate') {
        $reader = if ($writer -eq 'baseline') { 'candidate' } else { 'baseline' }
        $env:KNE_EXCHANGE_ROOT = Join-Path $root "project-$writer"
        foreach ($role in $writer, $reader) {
            $env:KNE_EXCHANGE_STEP = if ($role -eq $writer) { 'write' } else { 'read' }
            $env:KNE_EXCHANGE_COMPARE = if ($writer -eq 'candidate' -and $role -eq $reader) {
                Join-Path $root 'project-baseline'
            } else { $null }
            $name = "$writer-$env:KNE_EXCHANGE_STEP"
            Push-Location "$root/$role/src"
            try {
                dotnet test KNE.Tests/KNE.Tests.csproj -c Release --no-build --filter 'FullyQualifiedName=KNE.Tests.Phase3.SlotExchangeTests.Exchange' --logger "trx;LogFileName=$name.trx" --results-directory $root
                if ($LASTEXITCODE) { throw "Exchange failed for $name" }
                # A successful test command with an empty filter is not evidence of compatibility.
                [xml] $report = Get-Content -LiteralPath "$root/$name.trx" -Raw
                if ($report.TestRun.ResultSummary.Counters.passed -ne '1') { throw "Missing test for $name" }
            } finally { Pop-Location }
        }
    }
} finally {
    $env:KNE_EXCHANGE_ROOT = $priorRoot
    $env:KNE_EXCHANGE_STEP = $priorStep
    $env:KNE_EXCHANGE_COMPARE = $priorCompare
}

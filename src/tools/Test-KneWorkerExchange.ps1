# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Run from src with a fresh output directory. Both commits must include the phase 3.0 fixtures.
param(
    [Parameter(Mandatory)][string] $Output,
    [string] $Baseline = 'aa41f73',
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
    # Redirect launches only in this throwaway test copy. Production builds
    # never consult an environment variable or a setting to select an EXE.
    $path = "$root/$role/src/KNE/Infrastructure/Diagnostics/EngineLaunch.cs"
    $source = [IO.File]::ReadAllText($path)
    $original = 'return CreateStartInfo(typeof(App).Assembly.Location, arguments);'
    if (!$source.Contains($original)) { throw "Unknown worker launcher in $commit" }
    $redirect = 'return CreateStartInfo(Environment.GetEnvironmentVariable("KNE_TEST_WORKER_DLL") ?? typeof(App).Assembly.Location, arguments);'
    [IO.File]::WriteAllText($path, $source.Replace($original, $redirect))
    Push-Location "$root/$role/src"
    try {
        dotnet build KNE.Tests/KNE.Tests.csproj -c Release
        if ($LASTEXITCODE) { throw "Build failed for $commit" }
    } finally { Pop-Location }
}

# RecordedWorker checks raw JSON, PublicSession checks the real session client.
# Include native termination, recovery after cancellation and debugger waits.
$filter = 'FullyQualifiedName~Phase3.SessionTests.RecordedWorker|FullyQualifiedName~Phase3.PublicSessionTests.B_ActionSequence|FullyQualifiedName~ProcessSessionTests|FullyQualifiedName~RemoteDebugTests|FullyQualifiedName~WorkerRunsPreludeAndMenuSeparately|FullyQualifiedName~Trigger_WorkerTransportsSubscription|FullyQualifiedName~ChildFailure_ReportsOriginalLongUnicodePathAndLine'
$prior = $env:KNE_TEST_WORKER_DLL
try {
    foreach ($client in 'baseline', 'candidate') {
        Push-Location "$root/$client/src"
        try {
            foreach ($worker in 'baseline', 'candidate') {
                $name = "$client-to-$worker"
                $env:KNE_TEST_WORKER_DLL = (Resolve-Path "$root/$worker/src/KNE/bin/Release/net11.0-windows/KNE.dll").Path
                Write-Output "Testing $name"
                dotnet test KNE.Tests/KNE.Tests.csproj -c Release --no-build --filter $filter --logger "trx;LogFileName=$name.trx" --results-directory $root
                if ($LASTEXITCODE) { throw "Exchange failed for $name" }
                [xml] $report = Get-Content -LiteralPath "$root/$name.trx" -Raw
                $passed = $report.TestRun.Results.UnitTestResult | Where-Object outcome -eq 'Passed'
                foreach ($suite in 'RecordedWorker', 'B_ActionSequence', 'ProcessSessionTests', 'RemoteDebugTests', 'WorkerRunsPreludeAndMenuSeparately', 'Trigger_WorkerTransportsSubscription', 'ChildFailure_ReportsOriginalLongUnicodePathAndLine') {
                    if (!($passed | Where-Object testName -Match $suite)) { throw "Missing $suite for $name" }
                }
            }
        } finally { Pop-Location }
    }
} finally { $env:KNE_TEST_WORKER_DLL = $prior }

# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Run from src, outside other builds and tests. Preserve each archive and raw
# sample so that changes in order, failed assertions or missing rows are visible.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Output,
    [string] $Baseline = '1625061',
    [string] $Candidate = 'HEAD',
    [string] $Reference = '6ab286b',
    [switch] $Acceptance,
    [switch] $WindowBreakdown
)
$ErrorActionPreference = 'Stop'
if ($Acceptance -and $WindowBreakdown) { throw 'Choose either Acceptance or WindowBreakdown.' }
if (!(Test-Path 'KNE.slnx') -or (Test-Path -LiteralPath $Output)) {
    throw 'Run from src and use a new directory for the archives and measurements.'
}
$root = (New-Item -ItemType Directory -Path $Output).FullName
$revisions = [ordered]@{ previous = $Baseline; current = $Candidate; reference = $Reference }
$filter = 'FullyQualifiedName~Phase3.SessionLifetimeMeasurements.LifetimeThenCommands'
$pairs = 20
if ($Acceptance) {
    $revisions.Remove('previous')
    $filter = 'FullyQualifiedName~Phase3.SessionAcceptance.Compare'
    $pairs = 10
} elseif ($WindowBreakdown) {
    $revisions.Remove('previous')
    $filter = 'FullyQualifiedName~Phase3.WindowBreakdown.TwoWindows'
    $pairs = 5
}
foreach ($role in $revisions.Keys) {
    $revision = $revisions[$role]
    $commit = git rev-parse --verify --end-of-options "$revision^{commit}"
    if ($LASTEXITCODE) { throw "Unknown revision $revision" }
    "$role $commit" | Tee-Object -FilePath "$root/revisions.txt" -Append
    git -C .. archive --format=zip "--output=$root/$role.zip" $commit src LICENSE LICENSE-EXCEPTION
    if ($LASTEXITCODE) { throw "Archive failed for $commit" }
    [IO.Compression.ZipFile]::ExtractToDirectory("$root/$role.zip", "$root/$role")
    $probes = if ($WindowBreakdown) { 'WindowBreakdown' } else { 'SessionLifetimeMeasurements', 'IpcClientMeasurements' }
    foreach ($probe in $probes) {
        Copy-Item -LiteralPath "$PSScriptRoot/$probe.cs.txt" -Destination "$root/$role/src/KNE.Tests/Phase3/$probe.cs"
    }
    if ($WindowBreakdown) {
        # Only in the disposable diagnostic build. Record the synchronous
        # OS tree termination separately from the remaining WPF cleanup.
        $file = "$root/$role/src/KNE/Runtime/Worker/ProcessGameSession.cs"
        $source = [IO.File]::ReadAllText($file)
        $call = 'process.Kill(entireProcessTree: true);'
        if ($source.Split([string[]]@($call), [StringSplitOptions]::None).Count -ne 2) {
            throw 'Unexpected worker termination path'
        }
        $timed = '{ var t = System.Diagnostics.Stopwatch.GetTimestamp(); ' + $call +
            ' System.AppContext.SetData("KNE.Probe." + process.Id, System.Diagnostics.Stopwatch.GetElapsedTime(t)); }'
        [IO.File]::WriteAllText($file, $source.Replace($call, $timed))
    }
    if ($Acceptance) {
        $tests = "$root/$role/src/KNE.Tests/Phase3"
        Copy-Item "$PSScriptRoot/SessionAcceptance.cs.txt" "$tests/SessionAcceptance.cs"
        Copy-Item "$PSScriptRoot/../KNE.Tests/Phase3/ProgramMeasurements.cs" "$tests/ProgramMeasurements.cs"

        # Only the archived test driver changes. The outer loop below supplies
        # AB/BA ordering across revisions instead of repeating A/A internally.
        $file = "$tests/SessionMeasurements.cs"
        $driver = [IO.File]::ReadAllText($file).Replace("`r", '')
        $loop = 'for (int pair = 1; pair <= 5; pair++)' + "`n        " + 'foreach (char arm in pair % 2 == 1 ? "AB" : "BA")'
        if ([regex]::Matches($driver, [regex]::Escape($loop)).Count -ne 2) { throw 'Unexpected A/A driver' }
        $once = 'int pair = int.Parse(Environment.GetEnvironmentVariable("KNE_ACCEPT_PAIR")!);' + "`n        " +
            'char arm = Environment.GetEnvironmentVariable("KNE_ACCEPT_ARM")![0];'
        [IO.File]::WriteAllText($file, $driver.Replace($loop, $once))
    }
    Push-Location "$root/$role/src"
    try {
        dotnet build KNE.Tests/KNE.Tests.csproj -c Release *> "$root/build-$role.log"
        if ($LASTEXITCODE) { throw "Build failed, see build-$role.log" }
    } finally { Pop-Location }
}

$previous = @{}
foreach ($key in 'KNE_TEST_PROFILE', 'KNE_GPU_TEST', 'KNE_PHASE3_MEASURE', 'KNE_ACCEPT_PAIR', 'KNE_ACCEPT_ARM') {
    $previous[$key] = [Environment]::GetEnvironmentVariable($key)
}
$life = @()
$commands = @()
try {
    $env:KNE_TEST_PROFILE = 'CI'
    $env:KNE_GPU_TEST = '0'
    foreach ($pair in 1..$pairs) {
        # Repeat both comparisons in five-pair batches. Each arm is a fresh
        # test host. Alternating the first side also reverses the repeat.
        $against = if (!$Acceptance -and !$WindowBreakdown -and ($pair - 1) % 10 -lt 5) { 'previous' } else { 'reference' }
        $arms = if ($pair % 2) { 'A', 'B' } else { 'B', 'A' }
        foreach ($arm in $arms) {
            $role = if ($arm -eq 'A') { $against } else { 'current' }
            $path = "$root/$pair-$arm.tsv"
            $env:KNE_PHASE3_MEASURE = $path
            if ($Acceptance) {
                $env:KNE_ACCEPT_PAIR = "$pair"
                $env:KNE_ACCEPT_ARM = $arm
            }
            Push-Location "$root/$role/src"
            try {
                dotnet test KNE.Tests/KNE.Tests.csproj -c Release --no-build `
                    --filter $filter *> "$path.log"
                if ($LASTEXITCODE) { throw "Measurement failed, see $path.log" }
            } finally { Pop-Location }

            if ($WindowBreakdown) {
                $rows = Get-Content -LiteralPath $path -Encoding utf8
                if ($rows.Count -ne 7) { throw "Incomplete window timings in $path" }
                foreach ($row in $rows[1..6]) { $life += "$pair`t$arm`t$row" }
                continue
            }
            $lines = Get-Content -LiteralPath "$path.life" -Encoding utf8
            if ($lines.Count -ne 2) { throw "Expected one window measurement in $path.life" }
            $life += "$pair`t$arm`t" + $lines[1]
            $metrics = Import-Csv -LiteralPath "$path.client" -Delimiter "`t"
            if ($metrics.Count -ne 180) { throw "Incomplete command route in $path.client" }
            foreach ($group in ($metrics | Group-Object command)) {
                if ($group.Count -ne 30) { throw "Incomplete $($group.Name) in $path.client" }
                $ms = @($group.Group | ForEach-Object { [double]$_.client_ms } | Sort-Object)
                $bytes = @($group.Group | ForEach-Object { [long]$_.allocated } | Sort-Object)
                # With n=30 the nearest-rank p95 is observation 29.
                $commands += @($pair, $arm, $group.Name, (($ms[14]+$ms[15])/2), $ms[28], (($bytes[14]+$bytes[15])/2)) -join "`t"
            }
        }
        Write-Output "Pair $pair complete ($against)"
    }
} finally {
    foreach ($key in $previous.Keys) { [Environment]::SetEnvironmentVariable($key, $previous[$key]) }
}
$utf8 = [Text.UTF8Encoding]::new($false)
if ($WindowBreakdown) {
    [IO.File]::WriteAllLines("$root/windows.tsv", [string[]](@("pair`tarm`t" + $rows[0]) + $life), $utf8)
    return
}
[IO.File]::WriteAllText("$root/lifetime.tsv", "pair`tarm`t" + $lines[0] + "`n" + ($life -join "`n") + "`n", $utf8)
[IO.File]::WriteAllText("$root/commands.tsv", "pair`tarm`tcommand`tmedian_ms`tp95_ms`tallocated`n" + ($commands -join "`n").Replace(',', '.') + "`n", $utf8)

if ($Acceptance) { & "$PSScriptRoot/Summarize-KneSessionAcceptance.ps1" -Root $root -Pairs $pairs }

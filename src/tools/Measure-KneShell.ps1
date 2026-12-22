# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Run in a separate pwsh process without other tests or profiling. Both inputs
# must contain the 4.0 observation tests. Their executable code can be older.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Output,
    [string]$Before = 'fe558fd',
    [string]$After = 'HEAD',
    [switch]$Recheck
)
$ErrorActionPreference = 'Stop'
if ($env:KNE_PHASE4_CAPTURE -or $env:KNE_PHASE3_CAPTURE) { throw 'Refusing to overwrite reference observations.' }
$repo = (Resolve-Path "$PSScriptRoot/../..").Path
$root = (New-Item -ItemType Directory -Path $Output).FullName
$revisions = [ordered]@{ before = $Before; after = $After }
if ($Recheck) {
    # Use one observer for both sides. The 4.0 observer closed Game at Loaded
    # and skipped the Application check on worker exit, skewing root timings.
    $hook = "$PSScriptRoot/../KNE.Tests/Phase4/Baseline/StartupHook.cs.txt"
    "observer $((Get-FileHash $hook).Hash)" | Add-Content "$root/revisions.txt" -Encoding utf8
}
foreach ($side in $revisions.Keys) {
    $revision = $revisions[$side]
    $commit = git -C $repo rev-parse --verify --end-of-options "$revision^{commit}"
    if ($LASTEXITCODE) { throw "Unknown revision $revision" }
    "$side $commit" | Add-Content "$root/revisions.txt" -Encoding utf8
    git -C $repo archive --format=zip "--output=$root/$side.zip" $commit
    if ($LASTEXITCODE) { throw "Cannot archive $commit" }
    [IO.Compression.ZipFile]::ExtractToDirectory("$root/$side.zip", "$root/$side")
    if ($Recheck) { Copy-Item $hook "$root/$side/src/KNE.Tests/Phase4/Baseline/StartupHook.cs.txt" -Force }
    Push-Location "$root/$side/src"
    try {
        dotnet build KNE.slnx -c Release *> "$root/$side.log"
        if ($LASTEXITCODE) { throw "See $root/$side.log" }
    } finally { Pop-Location }
}

# Use distinct test processes. Otherwise test ordering changes which WPF and
# Roslyn assemblies are warm. Each role verifies its semantic trace as usual.
$groups = [ordered]@{
    editor = 'Phase4.LaunchTests.EditorExecutable'
    player = 'Phase4.GameLaunchTests.GameExecutable'
    keyboard = 'Phase4.PresentationTests.A_MenuAndKeyboard'
    replay = 'Phase4.PresentationTests.B_ChoiceAndInput'
    overlay = 'Phase4.OverlayTests.E_ScreenOrder'
    plugin = 'Phase4.ShellPluginTests.E_SourceAndBinary'
    window = 'Compatibility.PlayerTests.C_GpuWindow'
}
foreach ($n in 1..5) {
    $order = if ($n % 2) { 'before','after' } else { 'after','before' }
    if ($Recheck) { [array]::Reverse($order) }
    foreach ($side in $order) {
        $path = (New-Item -ItemType Directory "$root/$side-$n").FullName
        $env:KNE_PHASE4_TIMINGS = $path
        Push-Location "$root/$side/src"
        try {
            foreach ($group in $groups.Keys) {
                $env:KNE_TEST_PROFILE = if ($group -eq 'window') { 'GPU' } else { 'CI' }
                $env:KNE_GPU_TEST = if ($group -eq 'window') { '1' } else { '0' }
                $env:KNE_EXPORT_SMOKE = if ($group -eq 'player') { '1' } else { '0' }
                $filter = "FullyQualifiedName=KNE.Tests.$($groups[$group])"
                dotnet test KNE.Tests/KNE.Tests.csproj -c Release --no-build --filter $filter `
                    --logger "trx;LogFileName=$group.trx" --results-directory $path *> "$path/$group.log"
                if ($LASTEXITCODE) { throw "See $path/$group.log" }
                [xml]$trx = Get-Content "$path/$group.trx" -Raw -Encoding utf8
                $counts = $trx.TestRun.ResultSummary.Counters
                $expected = if ($group -eq 'window') { 2 } else { 1 }
                if ($counts.total -ne $expected -or $counts.passed -ne $expected) {
                    throw "Incomplete $side $n $group"
                }
            }
            foreach ($table in 'KNE','Game','replay','overlay','C-1280','C-960') {
                if (!(Test-Path "$path/$table.tsv")) { throw "Missing $table in $path" }
            }
            if (@(Import-Csv "$path/replay.tsv" -Delimiter "`t").Count -ne 60) { throw "Incomplete replay $path" }
            Write-Output "Pair $n $side passed"
        } finally { Pop-Location }
    }
}

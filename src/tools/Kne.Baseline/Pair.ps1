# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Output,
    [string] $Before = '2c6dae8',
    [string] $After = 'HEAD',
    [switch] $Smoke,
    [switch] $FollowUp,
    [switch] $Session,
    [switch] $SessionRecheck,
    [ValidateSet('All','Motion','NonMotion')] [string] $Subset = 'All',
    [string] $SessionReference,
    [switch] $OriginalMotionOrder
)

$ErrorActionPreference = 'Stop'
if (@($Smoke, $FollowUp, $Session).Where({ $_.IsPresent }).Count -gt 1) {
    throw 'Choose only one of Smoke, FollowUp or Session.'
}
if ($Subset -ne 'All' -and !$SessionRecheck) { throw 'Subset requires -SessionRecheck' }
if ($SessionRecheck -and !$Session) { throw 'SessionRecheck requires -Session' }
if ($OriginalMotionOrder -and $Subset -ne 'Motion') { throw 'OriginalMotionOrder requires -Subset Motion' }
if ($SessionReference -and !$Session) { throw 'SessionReference requires -Session' }
if ($SessionReference) { $SessionReference = (Resolve-Path -LiteralPath $SessionReference).Path }
$root = [IO.Path]::GetFullPath($Output, $PWD.Path)
if (Test-Path -LiteralPath $root) { throw 'Choose a new directory.' }
if (Get-Process KNE -ErrorAction SilentlyContinue) { throw 'Close KNE first.' }
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
try {
    if ([Security.Principal.WindowsPrincipal]::new($identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'Run this profile without elevation.'
    }
} finally { $identity.Dispose() }

$repo = (Resolve-Path "$PSScriptRoot/../../..").Path
$null = New-Item -ItemType Directory -Path $root
$builds = [ordered]@{}
foreach ($name in 'before','after') {
    $ref = if ($name -eq 'before') { $Before } else { $After }
    $commit = git -C $repo rev-parse --verify --end-of-options "$ref^{commit}"
    if ($LASTEXITCODE) { throw "Unknown commit $ref" }
    $folder = "$root/$name"
    $null = New-Item -ItemType Directory -Path "$folder/input/data"
    git -C $repo archive --format=zip "--output=$folder/source.zip" $commit
    if ($LASTEXITCODE) { throw "Cannot export $commit" }
    [IO.Compression.ZipFile]::ExtractToDirectory("$folder/source.zip","$folder/tree")
    Push-Location "$folder/tree/src"
    try {
        # Build inside the snapshot so global.json selects its own SDK.
        $sdk = dotnet --version
        if ($LASTEXITCODE) { throw "Missing SDK for $commit" }
        pwsh -NoProfile -File tools/Kne.Baseline/Build.ps1
        if ($LASTEXITCODE) { throw "Build failed for $commit" }
        $driver = @(Get-ChildItem tools/Kne.Baseline/bin/Release/*/Kne.Baseline.exe)
        if ($driver.Count -ne 1) { throw "Ambiguous driver for $commit" }
        $builds[$name] = [ordered]@{
            commit = $commit
            sdk = $sdk
            manifest = (Get-FileHash KNE.Tests/Compatibility/SHA256SUMS).Hash
            driver = [IO.Path]::GetRelativePath($PWD.Path, $driver[0].FullName)
        }
    } finally { Pop-Location }
}
if ($builds.before.manifest -ne $builds.after.manifest) { throw 'Different fixture manifests' }
$os = Get-CimInstance Win32_OperatingSystem
[ordered]@{
    builds = $builds
    os = $os.Caption
    version = $os.Version
    cpu = Get-CimInstance Win32_Processor | Select-Object Name, NumberOfCores, NumberOfLogicalProcessors
    controllers = @(Get-CimInstance Win32_VideoController | Select-Object Name, DriverVersion,
        CurrentHorizontalResolution, CurrentVerticalResolution, CurrentRefreshRate)
    power = powercfg /GETACTIVESCHEME
} | ConvertTo-Json -Depth 5 | Set-Content "$root/machine.json" -Encoding utf8

function Invoke-PairedRound([string] $Name, [string] $Fixtures, [string] $Roles, [int] $Seconds) {
    $rounds = if ($Smoke) { 1 } else { 5 }
    foreach ($number in 1..$rounds) {
        # The unchanged driver of each revision runs exactly one fresh/repeat pair.
        # Alternate revision and host order together. Keep the original raw logs.
        $order = 'before','after'
        $ids = $Fixtures.Split(',')
        $hosts = $Roles.Split(',')
        if ($number % 2 -eq 0) {
            [array]::Reverse($order)
            [array]::Reverse($hosts)
            [array]::Reverse($ids)
        }
        # Recheck the same pair numbers in opposite revision order, preserving
        # the sign of after minus before and the warm-up order inside each run.
        # Repeat an isolated Motion A/A in the original order without
        # running unrelated profiles or changing the before/after labels.
        if ($SessionRecheck -and !$OriginalMotionOrder) { [array]::Reverse($order) }
        foreach ($target in $order) {
            $folder = "$root/$target"
            $series = "$folder/$Name-$number"
            $source = "$series/data"
            Push-Location "$folder/tree/src"
            try {
                "$([DateTime]::UtcNow.ToString('o')) $target $Name $number" | Add-Content "$root/order.txt"
                & (Join-Path $PWD $builds[$target].driver) $series ($ids -join ',') ($hosts -join ',') 1 $Seconds
                if ($LASTEXITCODE) { throw "Launch failed in $series" }
            } finally { Pop-Location }
            # Stop a dedicated recapture early when the desktop has supplied
            # only a still image. Report.cs also checks the actual transition
            # against the first publication, even for apparently moving input.
            if ($Subset -eq 'Motion') {
                foreach ($cache in 'first','repeat') {
                    $display = "$source/Cmotion-export-1-$cache/display.csv"
                    if (@(Import-Csv $display | Select-Object -ExpandProperty hash -Unique).Count -lt 2) {
                        throw "No changing WGC frames in $display. Check the interactive desktop."
                    }
                }
            }
            foreach ($id in $ids) {
                $digest = "$folder/input/$id.sha256"
                if (Test-Path $digest) {
                    if ((Get-Content $digest) -ne (Get-Content "$series/$id.sha256")) { throw "Input changed for $id" }
                } else { Copy-Item "$series/$id.sha256" $digest }
            }
            foreach ($run in Get-ChildItem $source -Directory) {
                $key = $run.Name.Replace('-1-', "-$number-")
                Copy-Item -LiteralPath $run.FullName -Recurse -Destination "$folder/input/data/$key"
            }
        }
    }
}

if ($Smoke) {
    Invoke-PairedRound main Cmotion 'export,vm,scene' 3
} elseif ($Session) {
    # Match the 3.0 host probes. B adds the exported choice screen. Unlike
    # a single-revision baseline, each round uses a fresh publish on each side.
    if (!$SessionRecheck) {
        Invoke-PairedRound opening 'A,B,E' export 0
    } elseif ($Subset -ne 'Motion') {
        # Isolate plugin startup from launches of the menu and the choice scene.
        Invoke-PairedRound opening 'A,B' export 0
        Invoke-PairedRound plugin E export 0
    }
    if ($Subset -ne 'NonMotion') { Invoke-PairedRound motion Cmotion export 10 }
    if ($Subset -ne 'Motion') { Invoke-PairedRound graph D scene 0 }
} elseif ($FollowUp) {
    # Keep the second sample independent. Recheck memory during idle, short
    # graphics controls, menu returns, script startup and the large graph.
    Invoke-PairedRound motion Cmotion export 30
    Invoke-PairedRound controls 'Clive,Cflat,Cblind' vm 5
    Invoke-PairedRound start A export 0
    Invoke-PairedRound scripts B vm 0
    Invoke-PairedRound graph D scene 0
} else {
    Invoke-PairedRound main Cmotion 'export,vm,scene' 30
    Invoke-PairedRound start A 'export,vm' 0
    Invoke-PairedRound static C 'export,vm,scene,frame' 0
    Invoke-PairedRound controls 'Clive,Cflat,Cblind' vm 5
    Invoke-PairedRound scripts B 'export,vm' 0
    Invoke-PairedRound plugin E export 0
    Invoke-PairedRound graph D 'vm,scene' 0
}
$profile = if ($Smoke) { 'Smoke' } elseif ($FollowUp) { 'FollowUp' } elseif ($Session) { 'Session' } else { 'Full' }
if ($Subset -ne 'All') { $profile = "Session$Subset" }
foreach ($name in $builds.Keys) {
    $folder = "$root/$name"
    dotnet run --file "$PSScriptRoot/Report.cs" -- ($builds[$name].commit) "$folder/report" "$folder/input"
    if ($LASTEXITCODE) { throw "Report failed for $name" }
    & "$PSScriptRoot/Verify.ps1" -Report "$folder/report" -Series $profile
}
$reference = "$repo/docs/architecture/performance"
if ($SessionReference) {
    # Phase 4 has complete .NET 11 A/A launch samples for B as well.
    $reference = $SessionReference
} elseif ($Session) {
    # Use the .NET 11 launch spread, including the 10-second motion profile.
    # B had no host timing in 3.0. Check its inputs against the original fixture
    # but leave the A/A span unknown rather than mixing runtime versions.
    $reference = "$root/reference"
    $null = New-Item -ItemType Directory -Path $reference
    Copy-Item "$repo/docs/architecture/phase-3/hosts/samples.tsv" "$reference/samples.tsv"
    Copy-Item "$repo/docs/architecture/phase-3/hosts/runs.tsv" "$reference/runs.tsv"
    Get-Content "$repo/docs/architecture/performance/runs.tsv" -Encoding utf8 |
        Where-Object { $_ -clike 'B-export-*' } |
        Add-Content "$reference/runs.tsv" -Encoding utf8
}
dotnet run --file "$PSScriptRoot/Compare.cs" -- "$root/before/report" "$root/after/report" $reference "$root/paired.tsv"
if ($LASTEXITCODE) { throw 'Comparison failed' }

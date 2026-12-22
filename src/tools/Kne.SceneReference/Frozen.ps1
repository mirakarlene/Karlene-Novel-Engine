# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Exercise the real WGC report guard on a copy, keeping timestamps,
# publication events and all other samples intact.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Report,
    [Parameter(Mandatory)][string]$Output
)
$ErrorActionPreference = 'Stop'
$root = (New-Item -ItemType Directory -Path $Output).FullName
$driver = "$PSScriptRoot/../Kne.Baseline/Report.cs"
$commit = (Get-Content -Raw "$Report/revision.txt").Trim()
[IO.Compression.ZipFile]::ExtractToDirectory((Resolve-Path "$Report/raw.zip").Path, "$root/source")
dotnet run --file $driver -- $commit "$root/control" "$root/source"
if ($LASTEXITCODE) { throw 'Positive control failed' }
foreach ($table in 'samples','summary','ipc','runs') {
    $expected = [IO.File]::ReadAllText((Resolve-Path "$Report/$table.tsv").Path).ReplaceLineEndings()
    if ([IO.File]::ReadAllText("$root/control/$table.tsv").ReplaceLineEndings() -cne $expected) {
        throw "Unexpected replay of $table"
    }
}

$run = 'Cmotion-export-1-repeat'
$file = "$root/source/data/$run/display.csv"
$frames = @(Get-Content $file)
if ($frames.Count -lt 3) { throw 'No capture' }
$hash = $frames[1].Split(',')[1]
$fixed = @($frames[0]) + @($frames[1..($frames.Count-1)] | ForEach-Object { $_.Split(',')[0] + ',' + $hash })
[IO.File]::WriteAllLines($file, [string[]]$fixed)
$PSNativeCommandUseErrorActionPreference = $false
dotnet run --file $driver -- $commit "$root/frozen" "$root/source" *> "$root/frozen.log"
if (!$LASTEXITCODE -or !(Select-String -Quiet -SimpleMatch "Missing WGC transition in $run" "$root/frozen.log")) {
    throw 'Frozen image did not trigger the WGC transition check'
}
"Rejected $run with $($frames.Count - 1) identical WGC samples."

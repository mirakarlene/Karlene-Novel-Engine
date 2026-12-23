# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

[CmdletBinding()]
param([Parameter(Mandatory)][string]$Root, [ValidateSet('reference','timing','replay')][string]$Mode,
      [int]$Rounds=5)
$ErrorActionPreference = 'Stop'
$Root = (Resolve-Path $Root).Path
if ($Mode -ne (Get-Content "$Root/mode.txt")) { throw 'Wrong build' }
$env:KNE_GPU_TEST = '1'
$env:KNE_TEST_PROFILE = 'GPU'
$env:KNE_FULL_INPUT = "$Root/input"
function Invoke-Capture($id, $width) {
    $env:KNE_FULL_OUTPUT = (New-Item -ItemType Directory "$Root/$id").FullName
    $env:KNE_FULL_WIDTH = "$width"
    dotnet test KNE.Tests/KNE.Tests.csproj -c Release --no-build --filter 'FullyQualifiedName=KNE.Tests.Phase6.FullCapture.Capture' --results-directory $Root --logger "trx;LogFileName=$id.trx" *> "$Root/$id.log"
    if ($LASTEXITCODE) { Get-Content "$Root/$id.log" -Tail 25; throw "See $id.log" }
    [xml]$result = Get-Content "$Root/$id.trx" -Raw
    $counts = $result.TestRun.ResultSummary.Counters
    if ($counts.total -ne 1 -or $counts.passed -ne 1 -or !(Test-Path "$Root/$id/timing.json")) { throw "Incomplete $id" }
    $id | Add-Content "$Root/order.txt"
    "$id passed"
}
Push-Location "$Root/tree/src"
try {
    if ($Mode -eq 'reference') {
        foreach ($side in 'first','repeat') {
            foreach ($width in 1280,960) { Invoke-Capture "$side-$width" $width }
        }
    } elseif ($Mode -eq 'replay') {
        foreach ($i in 1..$Rounds) { Invoke-Capture "$i-wpf" 1280 }
    } else {
        foreach ($i in 1..$Rounds) {
            $order = if ($i % 2) { 'A','B' } else { 'B','A' }
            foreach ($side in $order) { Invoke-Capture "$i-$side" 1280 }
        }
    }
} finally { Pop-Location }

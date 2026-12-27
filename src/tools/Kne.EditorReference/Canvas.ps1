# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$Root,
    [Parameter(Mandatory)][ValidateSet(1100,1500)][int]$Width,
    [string]$PresentMon,
    [switch]$Edit,
    [switch]$Special,
    [ValidateRange(0,15)][int]$InspectSeconds=0
)
$ErrorActionPreference='Stop'
if ($Special) { $Edit=$true }
if (Test-Path -LiteralPath $Root) { throw 'Use a fresh directory per size and run' }
$dir=(New-Item -ItemType Directory -Path $Root).FullName
# PresentMon is optional. Only the interactive run may reveal SDL windows.
$settings=@{
    KNE_CANVAS_TEST='1'; KNE_GPU_TEST='1'; KNE_TEST_PROFILE='GPU'; KNE_EMBEDDING_REPORT=$dir
    KNE_EMBEDDING_DESKTOP='0'; KNE_CANVAS_INSPECT=[string]$InspectSeconds
    KNE_CANVAS_EDIT=[int]$Edit.IsPresent
}
if ($Edit -and $PresentMon) { throw 'Motion recording uses the read-only reference trajectory' }
if ($InspectSeconds) {
    if ($PresentMon) { throw 'Keep manual inspection separate from motion timings' }
    $settings.KNE_EMBEDDING_DESKTOP='1'
}
if ($PresentMon) {
    $settings.KNE_EMBEDDING_DESKTOP='1'
    $settings.KNE_EDITOR_PM=(Resolve-Path -LiteralPath $PresentMon).Path
}
$old=@{}
try {
    foreach ($key in $settings.Keys) {
        $old[$key]=[Environment]::GetEnvironmentVariable($key)
        [Environment]::SetEnvironmentVariable($key,$settings[$key])
    }
    $route=if ($Special) { 'SpecialGraphs' } else { 'CanvasHosts' }
    dotnet test "$PSScriptRoot/../../KNE.Tests" -c Release --no-build --results-directory $dir --logger 'trx;LogFileName=canvas.trx' --filter "FullyQualifiedName~PreviewEmbeddingTests.$route&DisplayName~$Width"
    $count=if ($Special) { 22 } elseif ($Edit) { 12 } else { 4 }
    if ($LASTEXITCODE -or @(Get-ChildItem -LiteralPath $dir -Filter '*.png').Count -ne $count) {
        throw 'Missing canvas capture'
    }
}
finally {
    foreach ($key in $old.Keys) { [Environment]::SetEnvironmentVariable($key,$old[$key]) }
}
if ($PresentMon) { & "$PSScriptRoot/ReportCanvas.ps1" -Root $dir }

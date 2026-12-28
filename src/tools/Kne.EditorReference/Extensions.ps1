# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.0
param([Parameter(Mandatory)][string]$Root)
$ErrorActionPreference='Stop'
if (Test-Path -LiteralPath $Root) { throw 'Use a new report directory' }
$dir=(New-Item -ItemType Directory -Path $Root).FullName
$settings=@{
    KNE_CANVAS_TEST='1'
    KNE_GPU_TEST='1'
    KNE_TEST_PROFILE='GPU'
    KNE_EMBEDDING_REPORT=$dir
    KNE_PHASE4_TIMINGS=$dir
}
$old=@{}
try {
    foreach ($key in $settings.Keys) {
        $old[$key]=[Environment]::GetEnvironmentVariable($key)
        [Environment]::SetEnvironmentVariable($key,$settings[$key])
    }
    dotnet test "$PSScriptRoot/../../KNE.Tests" -c Release --no-build --results-directory $dir --logger 'trx;LogFileName=extensions.trx' --filter 'FullyQualifiedName~PreviewEmbeddingTests.ExtensionRoute|FullyQualifiedName~Compatibility.PluginTests.XamlLookupDoesNotRootRetiredPlugin|FullyQualifiedName~Phase9.ExtensionLifetimeTests|FullyQualifiedName~Phase4.ShellPluginTests.E_SourceAndBinary'
    if ($LASTEXITCODE) { throw 'Extension route failed' }
    # Require all three XAML lifetime cases and both window sizes even on a standalone run.
    $trx=[xml](Get-Content (Join-Path $dir 'extensions.trx') -Raw)
    $counts=$trx.TestRun.ResultSummary.Counters
    if ([int]$counts.total -ne 10 -or [int]$counts.passed -ne 10) { throw 'Expected 10 extension tests' }
    # A missing experimental build can leave dotnet test with no matching
    # tests and a zero exit code. Check every API, size and capture by name.
    foreach ($name in 'stock.tsv','derived.tsv','plugin-roots.tsv') {
        $file=Join-Path $dir $name
        $samples=Import-Csv -LiteralPath $file -Delimiter "`t"
        if (($samples.cycle -join ',') -ne '1,5,10') { throw "Missing unload samples in $file" }
    }
    foreach ($api in 'Vulkan','OpenGL') {
        foreach ($width in 1100,1500) {
            foreach ($stage in 'wpf','disabled') {
                $file=Join-Path $dir "extensions-$api-$width-$stage.png"
                if (!(Test-Path -LiteralPath $file -PathType Leaf)) { throw "Missing $file" }
            }
        }
    }
}
finally {
    foreach ($key in $old.Keys) { [Environment]::SetEnvironmentVariable($key,$old[$key]) }
}

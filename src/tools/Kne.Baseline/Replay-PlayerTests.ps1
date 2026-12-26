# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.4
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Package,[Parameter(Mandatory)][string]$Output)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$zip = (Resolve-Path "$Package/tests.zip").Path
if ((Get-FileHash $zip).Hash -cne (Get-Content "$Package/tests.sha256" -Raw).Trim()) { throw 'Test archive hash mismatch' }
$dir = (New-Item $Output -ItemType Directory).FullName
[IO.Compression.ZipFile]::ExtractToDirectory($zip,"$dir/tests")
$matrix = @{}
$summary = foreach ($suite in 'ci','gpu','regular','rollback','pump','recovery','player','preview','export',
                            'repeat','sound1','sound2','sound3','timing','cadence','export-repeat','final') {
    $assemblies = if ($suite -in 'ci','gpu') {
        'KNE.Tests','Kne.EditorProbe','Kne.GraphicsPrototype.Tests','Lidara.UI.Controls.Tests','Lidara.UI.Core.Tests','Lidara.UI.Skia.Tests'
    } else { 'KNE.Tests' }
    foreach ($assembly in $assemblies) {
        $rows = @(Import-Csv "$dir/tests/$suite-$assembly.csv")
        $passed = $rows.Where({ $_.outcome -ceq 'Passed' })
        $skipped = $rows.Where({ $_.outcome -ceq 'NotExecuted' })
        $failed = $rows.Where({ $_.outcome -ceq 'Failed' })
        if (!($passed.Count + $failed.Count) -or $rows.Count -ne $passed.Count + $skipped.Count + $failed.Count -or
            $rows.Where({ !$_.testName }).Count) { throw "Invalid results for $suite/$assembly" }
        if ($failed.Count) { Write-Warning "$suite/$assembly failed $($failed.Count) cases. Review before admission." }
        if ($assembly -eq 'KNE.Tests') { $matrix[$suite] = $rows.Where({ $_.outcome -cne 'NotExecuted' }).testName }
        [pscustomobject]@{ suite=$suite; assembly=$assembly; passed=$passed.Count; failed=$failed.Count; skipped=$skipped.Count }
    }
}
# A skipped xUnit theory can expand into several parameterized cases on GPU.
# Compare the two identical WPF runs as multisets, never add CI and GPU totals.
if (Compare-Object $matrix.regular $matrix.rollback -CaseSensitive) { throw 'WPF rollback coverage mismatch' }
if (Compare-Object $matrix.player $matrix.repeat -CaseSensitive) { throw 'Player repeat coverage mismatch' }
function Assert-CaseCount($suite,$part,$expected) {
    $count = @($matrix[$suite] -like "*.$part*").Count
    if ($count -ne $expected) { throw "$suite/$part expected $expected executed, found $count" }
}
foreach ($mode in 'framework_dependent','self_contained','single_file','portable','msix') {
    Assert-CaseCount regular "Publish_RealPlayer*mode: ""$mode""" 1
    Assert-CaseCount export "ExportTests.PackagedGame*""$mode""" $(if ($mode -eq 'single_file') { 2 } else { 1 })
}
Assert-CaseCount regular 'RealEditorProcessResolvesOverridesBeforeOpeningOneWpfOwner' 1
Assert-CaseCount final 'RealEditorProcessResolvesOverridesBeforeOpeningOneWpfOwner' 1
Assert-CaseCount export-repeat 'ExportTests.PackagedGame*framework_dependent' 1
Assert-CaseCount export 'ExportTests.MinimalMenu' 2
Assert-CaseCount player 'LidaraLaunchTests.RequiredApiCannotBecomeWpf' 2
Assert-CaseCount player 'LidaraLaunchTests.ExplicitWpfDoesNotProbeSdl' 1
Assert-CaseCount player 'LidaraLaunchTests.Minimal' 4
Assert-CaseCount player 'LidaraLaunchTests.RestartWithEditorPipe' 4
foreach ($run in 'player','repeat','sound1','sound2','sound3') {
    foreach ($api in 'vulkan','opengl') { Assert-CaseCount $run "LidaraLaunchTests.Full(api: ""$api""" 1 }
}
Assert-CaseCount recovery 'LidaraRecoveryTests.RecoverOnLiveWorker' 2
Assert-CaseCount timing 'LidaraRecoveryTests.PresentationTimingSurvivesRecovery' 1
Assert-CaseCount cadence 'LidaraRecoveryTests.PresentationModesSurviveRecovery' 1
Assert-CaseCount pump 'LidaraPumpTests.DispatcherAndVideoShareOneThreadWithoutAWorker' 2
$summary | Export-Csv "$dir/tests.csv" -NoTypeInformation

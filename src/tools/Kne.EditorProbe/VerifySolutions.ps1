# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output,
    [Parameter(Mandatory)][Alias('Api')][ValidateSet('CI','Compatibility','GPU','RoundTrip','Inspectors','Reference','ControlExport','NativeExport','Playtest','Graphics','Worker')][string]$Profile,
    [switch]$IsolatedChild)
$ErrorActionPreference='Stop'
[Console]::OutputEncoding=[Text.UTF8Encoding]::new($false)
if (!$IsolatedChild) {
    $root=(Resolve-Path -LiteralPath $Output).Path
    if(Test-Path "$root/$Profile.log"){throw 'Use a fresh report directory'}
    Add-Type -TypeDefinition ([IO.File]::ReadAllText("$PSScriptRoot/../Kne.PlayerProbe/InputDesktop.cs.txt"))
    $code=[InputDesktop]::Run([Environment]::ProcessPath,$PSCommandPath,$root,$Profile,
        [System.Management.Automation.Language.NullString]::Value,3600000)
    Get-Content "$root/$Profile.log" -Tail 6
    if ($code -ne 0){throw "$Profile failed ($code)"}
    return
}

# Some control tests create top-level windows. Keep the whole test process
# tree off the interactive desktop, including the WPF reference and worker.
Set-Location "$PSScriptRoot/../.."
try {
    & {
        switch($Profile){
            Compatibility { & ./tools/Invoke-KneCompatibility.ps1 -Profile All }
            Inspectors { & ./tools/Kne.EditorProbe/CompareInspectors.ps1 -Editor "$Output/editor/KNE.exe" -Output "$Output/comparison" -NoBuild }
            {$_ -in 'ControlExport','NativeExport'} {
                # Build from each embedded archive separately. The control export
                # has a sixth case without the checkout. SDK v2 launches run separately.
                $env:KNE_EXPORT_SMOKE='1'
                if($Profile -eq 'NativeExport'){
                    $filter='FullyQualifiedName~KNE.Tests.Compatibility.NativeExportTests.NativeBuild'
                    $minimum=5
                }else{
                    $filter='FullyQualifiedName~KNE.Tests.ProjectBuildTests.Publish_'
                    $minimum=6
                }
                dotnet test KNE.Tests/KNE.Tests.csproj -c Release --no-build --filter $filter --results-directory $Output --logger "trx;LogFileName=$Profile.trx"
                if($LASTEXITCODE){throw "$Profile failed"}
                [xml]$result=Get-Content "$Output/$Profile.trx" -Raw
                $counts=$result.TestRun.ResultSummary.Counters
                if([int]$counts.passed -lt $minimum -or $counts.passed -ne $counts.total){throw "Incomplete $Profile"}
            }
            Playtest {
                # The historical SDL + WPF bridge is compiled out of KNE.Control.
                # Run this last in a separate checkout, never over the delivery build.
                $env:KNE_GPU_TEST='1'
                $env:KNE_TEST_PROFILE='GPU'
                dotnet test KNE.Tests/KNE.Tests.csproj -c Release -p:KneLidaraPlaytest=true --filter FullyQualifiedName~KNE.Tests.Phase9.LidaraPreviewTests. --results-directory $Output --logger 'trx;LogFileName=Playtest.trx'
                if($LASTEXITCODE){throw 'Preview control failed'}
                [xml]$result=Get-Content "$Output/Playtest.trx" -Raw
                $counts=$result.TestRun.ResultSummary.Counters
                if([int]$counts.passed -lt 13 -or $counts.passed -ne $counts.total){throw 'Incomplete preview control'}
            }
            {$_ -in 'Reference','Graphics'} {
                # Exercise the actual archive inventory after building the control
                # solution, plus the WPF and v1 routes skipped by a software-only run.
                $env:KNE_GPU_TEST='1'
                $env:KNE_NATIVE_DESKTOP='1'
                $env:KNE_TEST_PROFILE='GPU'
                $families='ProjectBuildTests','Compatibility.NativeEditorTests',
                    'AccessibilityUiTests','AccessibilityPresentationTests','CompactParameterWindowsTests',
                    'Phase4.PluginBindingTests','Phase4.RoleCompositionTests','PluginSdkIntegrationTests','PluginSdkPresentationTests',
                    'PluginSdkRuntimeTests','ShaderAuthoringTests','WavePostProcessingTests'
                if($Profile -eq 'Graphics'){
                    # Exercise GPU-gated WPF families outside the default CI run.
                    $families='NativeGraphicsIntegrationTests','NativeGraphicsRendererTests','Phase4.PreviewGpuTests',
                        'SceneTransitionPresenterTests','ShaderGraphTests','ShaderPerformanceTests','ShaderRemovalTests'
                }
                $filter=($families | ForEach-Object {"FullyQualifiedName~KNE.Tests.$_."}) -join '|'
                # Foundation build isolation runs in the full CI profile.
                $filter="($filter)&FullyQualifiedName!~ProjectBuildTests.Foundation_&FullyQualifiedName!~ProjectBuildTests.Publish_"
                dotnet test KNE.Tests/KNE.Tests.csproj -c Release --no-build --filter $filter --results-directory $Output --logger "trx;LogFileName=$Profile.trx"
                if($LASTEXITCODE){throw "$Profile profile failed"}
                [xml]$result=Get-Content "$Output/$Profile.trx" -Raw
                $cases=@($result.TestRun.Results.UnitTestResult)
                if($cases.Where({$_.outcome -ne 'Passed'}).Count){throw 'Reference profile skipped a case'}
                foreach($family in $families){
                    if(!($cases.testName -like "KNE.Tests.$family.*")){throw "Missing family $family"}
                }
            }
            Worker {
                # Check the player shipped with this editor, then the legacy v1
                # bootstrap with a fresh disposable project and its own Game.dll.
                $env:KNE_NATIVE_SLOT_PROBE=(Resolve-Path "$Output/editor/NativePlayer/KNE.Player.Native.exe").Path
                $env:KNE_EXPORT_SMOKE='1'
                $filter='FullyQualifiedName~KNE.Tests.Phase8.NativeSlotTests.|FullyQualifiedName~KNE.Tests.Phase4.GameLaunchTests.'
                dotnet test KNE.Tests/KNE.Tests.csproj -c Release --no-build --filter $filter --results-directory $Output --logger 'trx;LogFileName=Worker.trx'
                if($LASTEXITCODE){throw 'Worker profile failed'}
                [xml]$result=Get-Content "$Output/Worker.trx" -Raw
                $counts=$result.TestRun.ResultSummary.Counters
                if([int]$counts.passed -lt 5 -or $counts.passed -ne $counts.total){throw 'Incomplete worker control'}
            }
            RoundTrip {
                # Read both the successful run and the recovered run in the control
                # editor. The test copies only the expected files to a fresh project.
                foreach($api in 'Vulkan','OpenGL'){
                    $saved=@(Get-ChildItem "$Output/main/$api-Acceptance" -Directory)
                    if($saved.Count -ne 1){throw "Missing or ambiguous editor output for $api"}
                    $env:KNE_EDITOR_ACCEPTANCE=$saved[0].FullName
                    foreach($mode in 'baseline','recovered'){
                        $parent="$Output/paired/$api-VerifyRoutes/$api-*"
                        if($mode -eq 'baseline'){$parent+='/baseline'}
                        $restored=@(Resolve-Path "$parent/$api-*/project")
                        if($restored.Count -ne 1){throw "Missing or ambiguous $mode for $api"}
                        $env:KNE_EDITOR_RECOVERY=$restored[0].Path
                        Write-Output "$api $env:KNE_EDITOR_ACCEPTANCE $env:KNE_EDITOR_RECOVERY"
                        $report="RoundTrip-$api-$mode.trx"
                        dotnet test KNE.Tests/KNE.Tests.csproj -c Release --no-build --filter FullyQualifiedName~NativeEditorRoundTripTests --results-directory $Output --logger "trx;LogFileName=$report"
                        if($LASTEXITCODE){throw "WPF reader failed for $api $mode"}
                        [xml]$result=Get-Content "$Output/$report" -Raw
                        if($result.TestRun.ResultSummary.Counters.passed -ne 2){throw 'Expected both editor sizes'}
                    }
                }
            }
            default {
                try { & ./tools/Invoke-KneTests.ps1 -Profile $Profile }
                finally {
                    # Preserve the failing cases too. The profile clears its old TRX before testing.
                    $report="TestResults/$Profile/KneTests.trx"
                    if(Test-Path -LiteralPath $report){Copy-Item -LiteralPath $report -Destination "$Output/$Profile.trx"}
                }
            }
        }
    } *> "$Output/$Profile.log"
} catch {
    $_ | Out-String >> "$Output/$Profile.log"
    exit 1
}

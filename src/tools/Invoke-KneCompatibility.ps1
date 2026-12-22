# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

[CmdletBinding()]
param(
    [ValidateSet('CI', 'GPU', 'Export', 'All')]
    [string] $Profile = 'CI'
)

$ErrorActionPreference = 'Stop'
$source = Split-Path -Parent $PSScriptRoot
$compat = Join-Path $source 'KNE.Tests/Compatibility'
$report = Join-Path $source ('artifacts/compatibility/' + [guid]::NewGuid().ToString('N'))
$profiles = if ($Profile -eq 'All') { 'CI', 'GPU', 'Export' } else { $Profile }
$required = @{
    CI = @(
        'Compatibility.PlayerTests.A_MenuAcceptsFirstClickTwiceAndWorkersExit'
        'Phase3.SessionTests.RecordedWorker'
        'Phase3.PublicSessionTests.B_ActionSequence'
        'Phase3.SnapshotTests'
        'Phase3.HistoryTests'
        'Phase3.PersistenceTests'
        'Phase3.ProgramPreparationTests'
        'Phase3.LuaMachineTests'
        'Phase3.IpcTests'
        'Phase3.SessionCompositionTests'
        'Phase4.LaunchTests'
        'Phase4.RoleCompositionTests'
        'Phase4.PresentationTests'
        'Phase4.ReceiverTests'
        'Phase4.WpfAdapterTests'
        'Phase4.PreviewAdapterTests'
        'Phase4.OverlayTests.E_ScreenOrder'
        'Phase4.ShellPluginTests.E_SourceAndBinary'
        'Phase4.PluginBindingTests.'
        'Phase4.PluginPreflightTests.'
        'Phase4.DivergenceTests.FirstDivergence'
        'PlayerSessionTests.'
        'Phase3.SessionTests.EmptyAnswerLimitIsExplicit'
        'Phase3.SessionTests.MismatchIncludesFirstChangedField'
        'Compatibility.ReplayTests.B_TimedChoiceInputAndGraph'
        'Compatibility.ReplayTests.B_OldSlotInFreshWorker'
        'Compatibility.PlayerTests.C_SceneCommands'
        'Compatibility.EditorTests.D_LargeGraphUndoAndBothPreviewsMatchPlayer'
        'Compatibility.PluginTests.Session_OldBinaryAndRecompiledSourceUseContracts'
        'Compatibility.PluginTests.E_ManifestVersionAndHostSpecificControls'
        'Compatibility.PluginTests.E_OldBinaryLoadsAgainstCurrentHostAndUnloads'
        'Compatibility.PluginTests.E_WorkerHonorsPluginSwitch'
        'ProcessSessionTests.Worker_IsSeparateProcess_TransportsUnicodeBranchesAndSaves'
        'GameSaveTests.'
        'ProjectCompatibilityTests.'
        'EditorPreviewTests.'
        'ScenePreviewUiTests.'
        'SceneTestingTests.TestingSurfaceUsesProjectViewportAndRuntimeDialogue'
        'GameplayUiTests.Configuration_GameAndPreviewRenderIdenticalGeometryFontsTextureAndButtons'
        'SceneTransitionPresenterTests.MenuTransitionsPresentBothScreensAndReleaseTheirSnapshots'
        'PluginSdkIntegrationTests.EditorManifest_InjectsToolbarContextAndTab'
        'PluginSdkPresentationTests.PlayerPluginScreen_UsesRealFactoryAndLiveState'
        'PluginSdkRuntimeTests.ManifestCallbackError_PreservesCSharpSourceLine'
        'ProjectSecurityPolicyTests.RestrictedPoliciesRejectCSharpBeforeCompilingOrExecutingIt'
        'MetaSystemRuntimeTests.ConsentRemembersBothDenialsAndApprovals'
        'ProjectBuildTests.ContentCopy_ExcludesProgressAndPrivateConfiguration'
    )
    GPU = @('Compatibility.PlayerTests.C_GpuWindow', 'Phase4.PreviewGpuTests.CloseWithActiveShader')
    Export = @('Compatibility.ExportTests.E_StandaloneLoadsSourcePlugin', 'Phase4.GameLaunchTests.GameExecutable')
}

# Check the complete input inventory before any scenario, even when running just one profile.
$manifest = Join-Path $compat 'SHA256SUMS'
$expected = @{}
foreach ($line in Get-Content -LiteralPath $manifest) {
    if ($line -cnotmatch '^([^ ]+)  ([A-F0-9]{64})$') { throw "Invalid manifest entry $line" }
    $expected.Add($Matches[1], $Matches[2])
}
foreach ($tree in 'Fixtures', 'Baseline') {
    foreach ($file in Get-ChildItem -LiteralPath (Join-Path $compat $tree) -Recurse -File -Force) {
        $path = $file.FullName.Substring($compat.Length + 1).Replace('\', '/')
        if ((Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash -cne $expected[$path]) {
            throw "Unexpected file or SHA-256 mismatch in $path"
        }
        $expected.Remove($path)
    }
}
if ($expected.Count) { throw "Missing compatibility inputs $($expected.Keys -join ', ')" }

New-Item -ItemType Directory -Path $report | Out-Null
Write-Host "Results in $report"
Copy-Item -LiteralPath $manifest -Destination $report
$commit = git -C $source rev-parse HEAD
if ($LASTEXITCODE) { throw 'Cannot determine Git revision' }
$metadata = [ordered]@{
    commit = $commit
    sdk = dotnet --version
    profiles = @($profiles)
    manifestSha256 = (Get-FileHash -LiteralPath $manifest).Hash
    passed = @{}
}
$variables = 'KNE_TEST_PROFILE', 'KNE_GPU_TEST', 'KNE_EXPORT_SMOKE', 'KNE_COMPAT_OUTPUT'
$previous = @{}
foreach ($key in $variables) { $previous[$key] = [Environment]::GetEnvironmentVariable($key) }
try {
    # A compatibility run must compare with the committed traces, never record new ones.
    if ($env:KNE_PHASE4_CAPTURE) { throw 'Unset KNE_PHASE4_CAPTURE before running compatibility checks.' }
    if ($env:KNE_PHASE3_CAPTURE) { throw 'Unset KNE_PHASE3_CAPTURE before running compatibility checks.' }
    $build = @()
    foreach ($mode in $profiles) {
        $env:KNE_TEST_PROFILE = if ($mode -eq 'GPU') { 'GPU' } else { 'CI' }
        $env:KNE_GPU_TEST = if ($mode -eq 'GPU') { '1' } else { '0' }
        $env:KNE_EXPORT_SMOKE = if ($mode -eq 'Export') { '1' } else { '0' }
        $env:KNE_COMPAT_OUTPUT = $report
        $names = @($required[$mode] | ForEach-Object { "KNE.Tests.$_" })
        $filter = ($names | ForEach-Object { "FullyQualifiedName~$_" }) -join '|'
        if ($mode -eq 'CI') {
            # Include the single portable presentation consumer, not every library's build matrix.
            $filter += '|(FullyQualifiedName~Foundation_ConsoleConsumerRunsWithoutDesktopFramework&DisplayName~Runtime.Presentation)'
        }
        dotnet test (Join-Path $source 'KNE.Tests/KNE.Tests.csproj') -c Release @build `
            --filter $filter --results-directory $report --logger "trx;LogFileName=$mode.trx"
        if ($LASTEXITCODE) { throw "$mode failed with exit code $LASTEXITCODE" }
        $build = @('--no-build')

        # VSTest can succeed with zero matches or skipped theories. Verify each required family.
        [xml] $trx = Get-Content -LiteralPath (Join-Path $report "$mode.trx") -Raw -Encoding UTF8
        $cases = @($trx.TestRun.Results.UnitTestResult)
        if ($cases.Count -ne [int]$trx.TestRun.ResultSummary.Counters.total -or
            @($cases | Where-Object outcome -NE 'Passed').Count) { throw "Incomplete $mode run" }
        foreach ($name in $names) {
            $minimum = switch -Regex ($name) {
                '\.(C_GpuWindow|CloseWithActiveShader|E_WorkerHonorsPluginSwitch|B_ActionSequence|E_StandaloneLoadsSourcePlugin)$' { 2 }
                '\.(RecordedWorker|MismatchIncludesFirstChangedField)$' { 6 }
                '\.SessionCompositionTests$' { 5 }
                '\.PresentationTests$' { 4 }
                '\.PreviewAdapterTests$' { 6 }
                '\.ReceiverTests$' { 6 }
                '\.WpfAdapterTests$' { 9 }
                '\.E_ScreenOrder$' { 2 }
                '\.LaunchTests$' { 10 }
                '\.RoleCompositionTests$' { 6 }
                '\.FirstDivergence$' { 4 }
                '\.PlayerSessionTests\.$' { 14 }
                default { 1 }
            }
            if (@($cases.testName -like "$name*").Count -lt $minimum) { throw "Missing scenario $name" }
        }
        if ($mode -eq 'CI' -and !($cases.testName -like '*Foundation_ConsoleConsumerRunsWithoutDesktopFramework*KNE.Runtime.Presentation*')) {
            throw 'Missing portable presentation replay and live transport'
        }
        $metadata.passed[$mode] = $cases.Count
    }
}
finally {
    foreach ($key in $variables) { [Environment]::SetEnvironmentVariable($key, $previous[$key]) }
    $metadata | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $report 'run.json') -Encoding UTF8
}

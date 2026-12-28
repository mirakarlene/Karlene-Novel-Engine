# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.2
param([Parameter(Mandatory)][string]$Root,[switch]$RunRoutes,[string]$CatalogSource)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if (Test-Path -LiteralPath $Root) { throw 'Use a new report directory' }
$dir=(New-Item $Root -ItemType Directory).FullName
$src=(Resolve-Path "$PSScriptRoot/../..").Path
$rows=Import-Csv "$PSScriptRoot/screens.tsv" -Delimiter "`t"
$byId=@{}
foreach ($row in $rows) { $byId.Add($row.id,$row) }

# Keep the WPF reference and the negative tests of 9.0a immutable.
# Associate additional partial classes with existing screens only in this run.
function Add-Source([string]$path,[string]$ids) {
    foreach ($id in $ids.Split(',')) {
        $byId[$id].sources+=",Editor/$path.cs"
    }
}
Add-Source Appearance/AppearanceSession appearance
Add-Source Dialogs/TranslationSession translations
Add-Source Script/ScriptEditor.Inspector inspector
Add-Source Testing/ShaderPreviewRevision shader-preview
Add-Source Workspace/MainWindow.BrowserPort 'files,file-menu,navigation'
Add-Source Workspace/MainWindow.Diagnostics analysis
if (!$CatalogSource -or (Test-Path "$CatalogSource/KNE/Editor/Workspace/MainWindow.ExtensionWorkspace.cs")) {
    Add-Source Workspace/MainWindow.ExtensionWorkspace 'workspace,plugins'
}
Add-Source Workspace/MainWindow.Operations 'import,build,game'
Add-Source Workspace/MainWindow.SettingsShell 'settings,plugins,plugin-new'
Add-Source Workspace/MainWindow.Shell 'home,workspace'
Add-Source Workspace/ParameterMetadata metadata
Add-Source Workspace/PluginDraft plugins
Add-Source Workspace/ProjectFormatCatalog formats
Add-Source Workspace/ProjectParameterSession 'project,project-build,danger'
Add-Source Workspace/SceneParameterSession scene
Add-Source Workspace/TutorialCatalog 'tutorial,help'
$rows | Export-Csv "$dir/screens.tsv" -Delimiter "`t" -NoTypeInformation
Copy-Item -LiteralPath "$PSScriptRoot/routes.tsv" -Destination $dir
# A replay checks this catalogue against its archived candidate, not the
# developer's current checkout. Inventory.ps1 still checks every source.
if ($CatalogSource) { return }
& "$PSScriptRoot/Inventory.ps1" -Catalog $dir -Output "$dir/current"

# Do not count registration as a UI test. Each row has a scope, an owner
# and either a repeatable route or an explicit boundary for this acceptance.
$matrix=@{}
function Register-Screens([string]$ids,[string]$scope,[string]$evidence,[string]$models='') {
    foreach ($file in $models.Split(',', [StringSplitOptions]::RemoveEmptyEntries)) {
        if (!(Test-Path -LiteralPath "$src/KNE.Editor.UI/$file.cs" -PathType Leaf)) { throw "Missing $file" }
    }
    if ($scope -eq 'forms') {
        foreach ($suite in $evidence.Split(',')) {
            if (!(Test-Path -LiteralPath "$PSScriptRoot/$suite.ps1")) { throw "Missing route $suite" }
        }
    }
    foreach ($id in $ids.Split(',')) {
        if ($id -cnotin $rows.id) { throw "Unknown screen $id" }
        $entry=$byId[$id]
        $matrix.Add($id,[pscustomobject]@{
            id=$id;name=$entry.name;owner=$entry.owner;routes=$entry.routes
            scope=$scope;evidence=$evidence;models=$models
        })
    }
}
Register-Screens 'settings,general,behavior,design' forms Settings SettingsSheet
Register-Screens hotkeys forms 'Settings,Service' 'HotkeySheet,HotkeyDraft'
Register-Screens versions forms Settings HistorySheet
Register-Screens plugins forms 'Settings,Service' SettingsDetails
Register-Screens plugin-new forms Service PluginLanguageSheet
Register-Screens 'help,tutorial' forms Service HelpSheets
Register-Screens break forms Service BreakSheet
Register-Screens 'create,compat' forms Creation CreationForms
Register-Screens templates forms Creation TemplateSheet
Register-Screens setup forms Creation SetupSheet
Register-Screens prompt forms 'Creation,Transfer' CreationForms
Register-Screens 'project,project-build,metadata' forms Parameters 'ProjectSheet,ProjectDetails'
Register-Screens scene forms Parameters SceneSheet
Register-Screens danger forms Parameters ParameterQuestion
Register-Screens 'formats,import' forms Transfer ImportSheets
Register-Screens translations forms Transfer TranslationSheet
Register-Screens 'message,build' forms Transfer TransferForms
Register-Screens theme forms Settings FormSurface
Register-Screens selectors platform 'System dialogs, application-side cancellation only'
Register-Screens 'duplicate,recover,loading' host 'WPF startup and recovery'
Register-Screens 'app,home,workspace' workspace '9.6а / Workspace'
Register-Screens 'files,file-menu,navigation' workspace '9.5б / Browser'
Register-Screens extension sdk '9.6б / Extensions'
Register-Screens 'analysis,game' workspace '9.6в / Operations'
Register-Screens 'remote,script,code,debug' host 'WPF documents and debugger / R15'
Register-Screens 'lua,graph,port-menu,search,library,warning,shaders,shader-preview' canvas '9.3 / R06-R07'
Register-Screens 'inspector,detached,choice,logic,narrative,color' canvas '9.5а / R09-R10'
Register-Screens 'preview,surface' preview '9.2 / R03-R05'
Register-Screens appearance appearance '9.4 / R08'
$rows | ForEach-Object {
    if (!$matrix.ContainsKey($_.id)) { throw "Unreviewed screen $($_.id)" }
    $matrix[$_.id]
} | Export-Csv "$dir/coverage.tsv" -Delimiter "`t" -NoTypeInformation
$matrix.Values | Group-Object scope | Select-Object Name,Count

# Compare declarations and creation sites without matching line numbers.
# Repeated sites in a partial class must still count separately.
function Get-WindowSites($path) {
    Import-Csv $path -Delimiter "`t" | Where-Object {
        $_.kind -eq 'Window' -or ($_.kind -eq 'new' -and $_.name -match '(Window|Dialog)$')
    } | ForEach-Object { "$($_.source) $($_.kind) $($_.name)" }
}
$baseline=Get-WindowSites "$PSScriptRoot/reference/sites.tsv"
$current=Get-WindowSites "$dir/current/sites.tsv"
$delta=@(Compare-Object $baseline $current -CaseSensitive)
$delta | Export-Csv "$dir/windows.tsv" -Delimiter "`t" -NoTypeInformation
"Window sites: $($baseline.Count) -> $($current.Count), differences: $($delta.Count)"

# The 9.2 preview and the two mutually exclusive compilation branches of
# the release check explain these additions. Reject further changes until reviewed.
$expected=@(
    '=> Editor/Testing/EditorPreview.LidaraWindow.cs new LidaraPreviewWindow'
    '=> Editor/Workspace/MainWindow.Builds.cs new ReleaseAnalysisWindow'
)
$actual=@($delta | ForEach-Object { "$($_.SideIndicator) $($_.InputObject)" })
if (Compare-Object $expected $actual -CaseSensitive) { throw "Review $dir/windows.tsv" }
if (!$RunRoutes) { return }

# The video thread and the workspace lease are exclusive. Never start the
# next route until its predecessor has produced both screenshots and a TRX.
$runs=[ordered]@{Settings=2;Parameters=2;Creation=2;Transfer=2;Service=2;Workspace=2;Operations=2;Extensions=10}
foreach ($case in $runs.Keys) {
    $folder=Join-Path $dir $case
    # Keep the evidence of completed form routes even if an adjacent
    # regression fails. Preserve the runner's failure, including missing PNGs.
    $failure=$null
    try { & "$PSScriptRoot/$case.ps1" -Root $folder | Out-Host }
    catch { $failure=$_ }
    $results=@(Get-ChildItem -LiteralPath $folder -Filter '*.trx' -File)
    if ($results.Count -ne 1) { throw "Missing or ambiguous TRX for $case" }
    $report=[xml](Get-Content $results[0].FullName -Raw)
    $counts=$report.TestRun.ResultSummary.Counters
    [pscustomobject]@{
        suite=$case;passed=$counts.passed;failed=$counts.failed
        captures=@(Get-ChildItem $folder -Filter '*.png').Count
        verified=(!$failure -and [int]$counts.total -eq $runs[$case] -and [int]$counts.passed -eq $runs[$case])
    } | Export-Csv "$dir/results.tsv" -Delimiter "`t" -NoTypeInformation -Append
    if ($failure) { throw $failure }
    if ([int]$counts.total -ne $runs[$case] -or [int]$counts.passed -ne $runs[$case]) {
        throw "Expected $($runs[$case]) passed tests for $case"
    }
}
Import-Csv "$dir/results.tsv" -Delimiter "`t" | Format-Table

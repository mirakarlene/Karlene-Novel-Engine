# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$dir=(New-Item $Output -ItemType Directory).FullName
$inventory="$PSScriptRoot/Inventory.ps1"
# The checked-in inventory records source hashes and line numbers from
# 9.0a. Reconstruct those files even when running from a later editor.
$revision=& "$PSScriptRoot/Revision.ps1"
git -C "$PSScriptRoot/../../.." archive -o "$dir/source.zip" $revision src/KNE src/KNE.Tests
if ($LASTEXITCODE) {throw 'Cannot export inventory baseline'}
[IO.Compression.ZipFile]::ExtractToDirectory("$dir/source.zip","$dir/tree")
$source="$dir/tree/src"
& $inventory -Output "$dir/verified" -Source $source -Verify

# Corrupt only private copies. A PowerShell exception unrelated to the
# expected invariant must not count as a successful negative case.
function Assert-Rejection([string]$Case,[string]$Expected,[hashtable]$Options) {
    if (!$Options.ContainsKey('Source')) { $Options.Source=$source }
    try { & $inventory -Output "$dir/$Case" -Verify @Options }
    catch {
        if (!$_.Exception.Message.StartsWith($Expected,[StringComparison]::Ordinal)) {throw}
        Write-Output "Rejected $Case"
        return
    }
    throw "Accepted $Case"
}

$catalog=(New-Item "$dir/catalog" -ItemType Directory).FullName
Copy-Item -LiteralPath "$PSScriptRoot/screens.tsv","$PSScriptRoot/routes.tsv" -Destination $catalog
$routes=Import-Csv "$catalog/routes.tsv" -Delimiter "`t"
$routes[0].inputs='D/not-present'
$routes | Export-Csv "$catalog/routes.tsv" -NoTypeInformation -Delimiter "`t"
Assert-Rejection missing 'Missing R01 input' @{Catalog=$catalog}
Copy-Item -LiteralPath "$PSScriptRoot/routes.tsv" -Destination $catalog
$rows=Import-Csv "$catalog/screens.tsv" -Delimiter "`t"
$rows[0].owner=$rows[0].id
$rows | Export-Csv "$catalog/screens.tsv" -NoTypeInformation -Delimiter "`t"
Assert-Rejection cycle 'Owner cycle' @{Catalog=$catalog}
$rows[0].owner='-'
$rows[1].id=$rows[0].id
$rows | Export-Csv "$catalog/screens.tsv" -NoTypeInformation -Delimiter "`t"
Assert-Rejection duplicate 'Duplicate ID' @{Catalog=$catalog}

# Build just the files read by Inventory. No project build or desktop needed.
$copy="$dir/copy"
$files=Import-Csv "$dir/verified/sources.tsv" -Delimiter "`t" | ForEach-Object {"KNE/$($_.source)"}
$files+=Import-Csv "$PSScriptRoot/screens.tsv" -Delimiter "`t" | ForEach-Object {"KNE.Tests/$($_.test)"}
foreach ($file in $files | Sort-Object -Unique) {
    $null=[IO.Directory]::CreateDirectory((Split-Path "$copy/$file"))
    Copy-Item -LiteralPath "$source/$file" -Destination "$copy/$file"
}
Add-Content "$copy/KNE/Editor/Workspace/MainWindow.xaml.cs" 'new Window();'
Assert-Rejection changed 'Review ' @{Source=$copy}
Set-Content "$copy/KNE/Editor/Unknown.cs" 'class Unknown : Window {}'
Assert-Rejection unmapped 'Unmapped editor file' @{Source=$copy}

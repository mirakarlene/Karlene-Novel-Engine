# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output,[string]$Candidate)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$revision=& "$PSScriptRoot/Revision.ps1" $Candidate
$repo=(Resolve-Path "$PSScriptRoot/../../..").Path
$dir=(New-Item -ItemType Directory -Path $Output).FullName
# Freeze the reference application and the two WPF traces together. The
# additional test is compiled only in this archive, never into the product.
git -C $repo archive -o "$dir/source.zip" $revision src LICENSE LICENSE-EXCEPTION docs/architecture/phase-7/references/640/events.jsonl docs/architecture/phase-7/references/1280/events.jsonl
if ($LASTEXITCODE) {throw 'Cannot export the reference commit'}
[IO.Compression.ZipFile]::ExtractToDirectory("$dir/source.zip","$dir/tree")
$src="$dir/tree/src"
# Candidate sources must still be mapped, but their line numbers and hashes
# are expected to change. Check the original source hashes in Test-Inventory.
$catalog=$PSScriptRoot
if ($Candidate -and (Test-Path "$src/KNE/Editor/Workspace/TutorialCatalog.cs")) {
    # 9.7 added editor partials. Keep the published 9.0 registry immutable.
    $catalog="$dir/catalog"
    & "$PSScriptRoot/Forms.ps1" -Root $catalog -CatalogSource $src
}
& "$PSScriptRoot/Inventory.ps1" -Output "$dir/inventory" -Source $src -Catalog $catalog -Verify:(!$Candidate)
Copy-Item -LiteralPath "$PSScriptRoot/Inputs.cs.txt" -Destination "$src/KNE.Tests/EditorInputs.cs"
$fixtures="$src/KNE.Tests/Compatibility"
$env:KNE_TEST_PROFILE='CI'
$env:KNE_GPU_TEST='0'
$env:KNE_EXPORT_SMOKE=$null

function Read-InputHashes([string]$folder) {
    $items=[Collections.Generic.SortedDictionary[string,string]]::new([StringComparer]::Ordinal)
    foreach ($f in Get-ChildItem -LiteralPath $folder -File -Recurse -Force) {
        $key=[IO.Path]::GetRelativePath($folder,$f.FullName).Replace('\','/')
        $items.Add($key,(Get-FileHash -LiteralPath $f.FullName).Hash)
    }
    foreach ($key in $items.Keys) { "$key`t$($items[$key])" }
}

function Invoke-ReferenceTest([string]$name) {
    dotnet test KNE.Tests -c Release --no-build --filter "FullyQualifiedName=KNE.Tests.Phase9.EditorInputs.$name" --results-directory "$trial/$name" --logger trx *> "$trial/$name.log"
    if ($LASTEXITCODE) {Get-Content "$trial/$name.log" -Tail 22;throw $name}
    $result=[xml](Get-Content "$trial/$name/*.trx" -Raw)
    $cases=@($result.TestRun.Results.UnitTestResult)
    if ($cases.Count -ne 1 -or $cases[0].outcome -ne 'Passed') {throw "Missing $name"}
}

function Assert-Reference([string]$file) {
    $actual=[IO.File]::ReadAllText("$trial/$file").Replace("`r`n","`n")
    $known=[IO.File]::ReadAllText("$PSScriptRoot/reference/$file").Replace("`r`n","`n")
    if ($actual -cne $known) {throw "Review $trial/$file against the 9.0a reference"}
}

Push-Location $src
try {
    dotnet build KNE.Tests -c Release -p:NuGetAudit=false *> "$dir/build.log"
    if ($LASTEXITCODE) {Get-Content "$dir/build.log" -Tail 10;throw 'Build'}
    $expected=foreach ($line in Get-Content "$fixtures/SHA256SUMS") {
        if ($line -match '^Fixtures/(.+)  ([A-F0-9]{64})$') { "$($Matches[1])`t$($Matches[2])" }
    }
    if ($expected.Count -ne 35 -or (Compare-Object $expected (Read-InputHashes "$fixtures/Fixtures") -CaseSensitive)) {
        throw 'Unexpected compatibility fixtures'
    }
    foreach ($id in 'first','second') {
        $trial=(New-Item -ItemType Directory "$dir/$id").FullName
        $data="$trial/inputs"
        Copy-Item -LiteralPath "$fixtures/Fixtures" -Destination $data -Recurse
        Copy-Item -LiteralPath "$data/C" -Destination "$data/Workshop" -Recurse
        # R16 needs a runnable project. Keep the intentionally incomplete
        # choices of R09 outside the project that will be exported.
        Copy-Item -LiteralPath "$data/C" -Destination "$data/Integrated" -Recurse
        Copy-Item -LiteralPath "$data/B/game/scenes/chapter.knegraph" -Destination "$data/Integrated/game/scenes"
        $null=New-Item -ItemType Directory "$data/profile","$data/reference"
        '{"Theme":"kne","RecentProjects":[],"ProjectsStoragePath":"","ApplicationPlugins":[]}' | Set-Content "$data/profile/settings.json"
        foreach ($size in 640,1280) {
            $lines=Get-Content "$dir/tree/docs/architecture/phase-7/references/$size/events.jsonl" |
                ConvertFrom-Json | Where-Object generation -eq 'choices' | ForEach-Object {
                    $answers=foreach ($option in $_.state.options) { $option.Text+'>'+($option.Target ?? '-') }
                    $_.action+'|'+($answers -join '|')+'|'+$_.state.port
                }
            $lines | Set-Content "$data/reference/$size.txt"
        }
        $env:KNE_EDITOR_INPUTS=$data
        Invoke-ReferenceTest Prepare
        Read-InputHashes $data | Set-Content "$trial/inputs.tsv"
        Assert-Reference inputs.tsv
        # Preserve a pristine tree for future replay. D creates frame-ids.json
        # when opened, so run WPF on an independent copy of the exact inputs.
        $env:KNE_EDITOR_INPUTS="$trial/work"
        Copy-Item -LiteralPath $data -Destination $env:KNE_EDITOR_INPUTS -Recurse
        if (Compare-Object (Get-Content "$trial/inputs.tsv") (Read-InputHashes $env:KNE_EDITOR_INPUTS) -CaseSensitive) {throw 'Bad copy'}
        Invoke-ReferenceTest Inspect
        Assert-Reference observed.txt
        if (Compare-Object (Get-Content "$trial/inputs.tsv") (Read-InputHashes $data) -CaseSensitive) {throw "Changed inputs: $id"}
    }
    foreach ($name in 'inputs.tsv','observed.txt') {
        if ((Get-FileHash "$dir/first/$name").Hash -ne (Get-FileHash "$dir/second/$name").Hash) {throw "Different $name"}
    }
    "Matched $revision"
}
finally { Pop-Location }

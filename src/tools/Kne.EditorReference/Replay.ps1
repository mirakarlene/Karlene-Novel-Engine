# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output,
      [string]$Reference,[string]$Candidate,[switch]$CleanPlayer)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if ($CleanPlayer -and (!$Candidate -or $Reference)) {
    throw 'CleanPlayer requires a candidate and two fresh observations'
}
$dir=(New-Item -ItemType Directory -Path $Output).FullName
if($Reference){$Reference=(Resolve-Path -LiteralPath $Reference).Path}
# Use the pinned export, input generator and two independent profiles of
# 9.0a. No trace code is compiled into the working solution or shipped SDK.
$revision=& "$PSScriptRoot/Revision.ps1" $Candidate
& "$PSScriptRoot/Run.ps1" -Output "$dir/base" -Candidate $Candidate
$src="$dir/base/tree/src"
foreach($part in 'Trace','Actions','Checks','Inspector'){
    Copy-Item -LiteralPath "$PSScriptRoot/$part.cs.txt" -Destination "$src/KNE.Tests/Editor$part.cs"
}
$env:KNE_EDITOR_PLAN="$PSScriptRoot/actions.tsv"
$env:KNE_TEST_PROFILE='CI'
$env:KNE_GPU_TEST='0'
foreach($key in 'KNE_EXPORT_SMOKE','KNE_EDITOR_RENDER','KNE_UI_ARTIFACTS','KNE_COMPACT_RENDER','KNE_RENDER_DIR'){
    Remove-Item -LiteralPath "Env:$key" -ErrorAction SilentlyContinue
}
function Read-Files([string]$root) {
    $items=[Collections.Generic.SortedDictionary[string,string]]::new([StringComparer]::Ordinal)
    foreach($f in Get-ChildItem -LiteralPath $root -File -Recurse -Force){
        $items.Add([IO.Path]::GetRelativePath($root,$f.FullName).Replace('\','/'),(Get-FileHash -LiteralPath $f.FullName).Hash)
    }
    foreach($name in $items.Keys){"$name$([char]9)$($items[$name])"}
}

function Assert-Pristine([string]$root){
    if(Compare-Object (Get-Content "$PSScriptRoot/reference/inputs.tsv") (Read-Files $root) -CaseSensitive){
        throw "Changed inputs: $root"
    }
}

function Invoke-Trace([int]$width,[string]$folder,[string]$record,[string]$fault=''){
    $data=if($folder.EndsWith('/record')){"$dir/base/first/inputs"}else{"$dir/base/second/inputs"}
    $trial=(New-Item -ItemType Directory "$dir/$folder").FullName
    "Starting $folder"
    $env:KNE_EDITOR_INPUTS="$trial/work"
    $env:KNE_EDITOR_WIDTH="$width"
    $env:KNE_EDITOR_TRACE=$record
    $env:KNE_EDITOR_FAULT=$fault
    Copy-Item -LiteralPath $data -Destination "$trial/work" -Recurse
    Assert-Pristine "$trial/work"
    Read-Files "$trial/work" | Set-Content "$trial/before.tsv"
    try {
        dotnet test KNE.Tests -c Release --no-build --filter 'FullyQualifiedName=KNE.Tests.Phase9.EditorInputs.Trace' --results-directory $trial --logger 'trx;LogFileName=trace.trx' *> "$trial/log.txt"
        $status=$LASTEXITCODE
    } finally {
        Read-Files "$trial/work" | Set-Content "$trial/after.tsv"
        Assert-Pristine $data
    }
    $trx=[xml](Get-Content "$trial/trace.trx" -Raw)
    $cases=@($trx.TestRun.Results.UnitTestResult)
    if($cases.Count -ne 1 -or !(Test-Path "$trial/closed.txt") -or (Get-Content "$trial/closed.txt" -Raw) -cne 'closed'){
        Get-Content "$trial/log.txt" -Tail 18
        throw "Incomplete $folder"
    }
    if($fault){
        $failure=Get-Content "$trial/first-error.json" -Raw|ConvertFrom-Json
        $expected=if($fault -eq 'drop'){'missing-layout'}else{'late-event'}
        if(!$status -or $cases[0].outcome -ne 'Failed' -or $failure.reason -cne $expected -or $failure.action.Command -ne 'preview'){
            throw "Unexpected fault result: $folder"
        }
    } elseif($status -or $cases[0].outcome -ne 'Passed'){
        Get-Content "$trial/log.txt" -Tail 18
        throw "Trace failed: $folder"
    }
}

Push-Location $src
try{
    dotnet build KNE.Tests -c Release --no-restore -p:NuGetAudit=false *> "$dir/trace-build.log"
    if($LASTEXITCODE){throw "Build failed, see $dir/trace-build.log"}
    [ordered]@{revision=$revision; sdk=(dotnet --version);
        os=[Environment]::OSVersion.VersionString; configuration='Release'; profile='CI'; gpuTests=$false;
        inputHash=(Get-FileHash "$PSScriptRoot/reference/inputs.tsv").Hash} | ConvertTo-Json | Set-Content "$dir/environment.json"
    foreach($width in 1500,1100){
        if($Reference){
            # Reuse only the published observations. Documents always come
            # from the pinned input generator, never from a previous run.
            $dest=(New-Item -ItemType Directory "$dir/$width/record").FullName
            foreach($file in 'events.jsonl','before.tsv','after.tsv','host.json','closed.txt'){
                Copy-Item -LiteralPath "$Reference/$width/record/$file" -Destination $dest
            }
        }else{
            Invoke-Trace $width "$width/record" ''
        }
        Invoke-Trace $width "$width/replay" "$dir/$width/record/events.jsonl"
        $check=(New-Item -ItemType Directory "$dir/$width/inspector").FullName
        $env:KNE_EDITOR_INPUTS="$check/work"
        Copy-Item -LiteralPath "$dir/base/first/inputs" -Destination "$check/work" -Recurse
        Assert-Pristine "$check/work"
        dotnet test KNE.Tests -c Release --no-build --filter 'FullyQualifiedName=KNE.Tests.Phase9.EditorInputs.StaleProvider' --results-directory $check --logger 'trx;LogFileName=inspector.trx' *> "$check/log.txt"
        if($LASTEXITCODE){throw "Inspector failed: $width"}
        $result=[xml](Get-Content "$check/inspector.trx" -Raw)
        if($result.TestRun.Results.UnitTestResult.outcome -ne 'Passed'){throw "Missing inspector: $width"}
    }
    foreach($mode in 'drop','previous'){
        Invoke-Trace 1500 $mode "$dir/1500/record/events.jsonl" $mode
    }
    $names=(Import-Csv "$PSScriptRoot/companion.tsv" -Delimiter ([char]9)).test
    $filter=($names | ForEach-Object {"FullyQualifiedName=$_"}) -join '|'
    dotnet test KNE.Tests -c Release --no-build --filter $filter --results-directory $dir --logger 'trx;LogFileName=companion.trx' *> "$dir/companion.log"
    if($LASTEXITCODE){throw 'Companion test failure'}
    $trx=[xml](Get-Content "$dir/companion.trx" -Raw)
    $tests=$trx.TestRun.Results.UnitTestResult
    if(@($tests | Where-Object outcome -ne 'Passed').Count){throw 'Skipped or failed companion tests'}
    $tests.testName | Sort-Object | Set-Content "$dir/companion.txt"
} finally { Pop-Location }

& "$PSScriptRoot/Review.ps1" -Path $dir -Candidate $Candidate -CleanPlayer:$CleanPlayer

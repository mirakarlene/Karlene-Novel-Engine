# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Base,[Parameter(Mandatory)][string]$Output,
    [ValidateSet('Costs','Short','Lifetime','Movement','Profile','Scale','Drain')][string]$Mode='Costs',
    [string]$PresentMon,[switch]$SoftwareMovement)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$basePath=(Resolve-Path $Base).Path
$src="$basePath/tree/src"
$dir=(New-Item -ItemType Directory $Output).FullName
if(!(Test-Path "$src/KNE.Tests/EditorInputs.cs") -or !(Test-Path "$basePath/source.zip")){throw 'Use the 9.0a reference tree'}
$env:KNE_EDITOR_PLAN="$PSScriptRoot/actions.tsv"
# Preserve the software baseline for the replay and CPU microbenchmarks.
# CI forces SoftwareOnly in AssemblyInfo.cs, which hides WPF presents.
$env:KNE_TEST_PROFILE=if($Mode -eq 'Lifetime' -or ($Mode -eq 'Movement' -and !$SoftwareMovement)){'Desktop'}else{'CI'}
$env:KNE_GPU_TEST='0'
$env:KNE_EDITOR_FAULT=$null
$env:KNE_EDITOR_TRACE=$null
$env:KNE_EDITOR_RENDER=$null
$env:KNE_UI_ARTIFACTS=$null
$env:KNE_EDITOR_PROBE=$null
if($Mode -eq 'Movement'){
    $env:KNE_EDITOR_PM=(Resolve-Path -LiteralPath $PresentMon).Path
    if((Get-FileHash $env:KNE_EDITOR_PM).Hash -ne '809c339627136cb618b1c702a330045614d90bed42a9a4c74f0d817d8142845a'){
        throw 'Expected PresentMon 2.6.1 x64'
    }
}
foreach($part in 'Trace','Actions','Checks','Costs','Workloads','Lifetime','Movement'){
    Copy-Item -LiteralPath "$PSScriptRoot/$part.cs.txt" -Destination "$src/KNE.Tests/Editor$part.cs"
}
Copy-Item "$PSScriptRoot/../Kne.Baseline/GpuMemory.cs" "$src/KNE.Tests/EditorGpuMemory.cs"
function Assert-Clean([string]$path){
    $files=@(Get-ChildItem -LiteralPath $path -File -Recurse -Force)
    $known=Get-Content "$PSScriptRoot/reference/inputs.tsv"
    if($files.Count -ne $known.Count){throw 'Input file count'}
    foreach($line in $known){
        $relative,$hash=$line.Split([char]9)
        if((Get-FileHash -LiteralPath "$path/$relative").Hash -ne $hash){throw $relative}
    }
}
function Invoke-Measurement([string]$id,[int]$width,[string]$side){
    $inputDir=if($side -eq 'a'){"$basePath/first/inputs"}else{"$basePath/second/inputs"}
    $trial=(New-Item -ItemType Directory "$dir/$width/$id").FullName
    Copy-Item -LiteralPath $inputDir -Destination "$trial/work" -Recurse
    Assert-Clean "$trial/work"
    $env:KNE_EDITOR_INPUTS="$trial/work"
    $env:KNE_EDITOR_WIDTH="$width"
    $env:KNE_EDITOR_SIDE=$side
    $case=$Mode
    "$Mode $width $id"
    dotnet test KNE.Tests -c Release --no-build --filter "FullyQualifiedName=KNE.Tests.Phase9.EditorInputs.$case" --results-directory $trial --logger 'trx;LogFileName=run.trx' *> "$trial/log.txt"
    if($LASTEXITCODE){Get-Content "$trial/log.txt" -Tail 22;throw $trial}
    $result=[xml](Get-Content "$trial/run.trx" -Raw)
    if($result.TestRun.Results.UnitTestResult.outcome -ne 'Passed'){throw "No measurement $trial"}
    Assert-Clean $inputDir
}
Push-Location $src
try{
    dotnet build KNE.Tests -c Release --no-restore -p:NuGetAudit=false *> "$dir/build.log"
    if($LASTEXITCODE){throw "Check $dir/build.log"}
    if($Mode -eq 'Profile'){
        foreach($side in 'trace','direct','batch'){Invoke-Measurement $side 1500 $side}
    }elseif($Mode -eq 'Movement'){
        foreach($side in 'capture','plain'){Invoke-Measurement $side 1500 $side}
    }elseif($Mode -in 'Lifetime','Scale','Drain'){
        foreach($width in 1500,1100){Invoke-Measurement 'single' $width 'a'}
    }else{foreach($round in 1..5){
        foreach($width in 1500,1100){
            $order=if($round%2){'a','b'}else{'b','a'}
            foreach($side in $order){Invoke-Measurement "$round-$side" $width $side}
        }
    }}
}finally{Pop-Location}

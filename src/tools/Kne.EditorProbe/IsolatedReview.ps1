# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output,
    [Parameter(Mandatory)][Alias('Api')][ValidateSet('Game','Recovery','Layers','Reference','Pan','Product','Cycles','Tabs','Pipes')][string]$Route,
    [switch]$IsolatedChild)
$ErrorActionPreference='Stop'
[Console]::OutputEncoding=[Text.UTF8Encoding]::new($false)
if(!$IsolatedChild){
    $root=(Resolve-Path -LiteralPath $Output).Path
    if(Test-Path "$root/$Route.log"){throw 'Use a fresh directory'}
    Add-Type -TypeDefinition ([IO.File]::ReadAllText("$PSScriptRoot/../Kne.PlayerProbe/InputDesktop.cs.txt"))
    $code=[InputDesktop]::Run([Environment]::ProcessPath,$PSCommandPath,$root,$Route,
        [System.Management.Automation.Language.NullString]::Value,3600000)
    Get-Content "$root/$Route.log" -Tail 6
    if($code){throw "$Route failed ($code)"}
    return
}

# These results describe application frames and actions. Only the separate
# visible runs can be used to measure actual display intervals.
Set-Location "$PSScriptRoot/../.."
try{
    & {
        switch($Route){
            Product {
                dotnet test KNE.slnx -c Release --no-build --results-directory "$Output/product" --logger trx
                if($LASTEXITCODE){throw 'Product tests'}
                if(!(Get-ChildItem "$Output/product" -Filter *.trx)){throw 'Missing test reports'}
            }
            Recovery {
                & ./tools/Kne.PlayerProbe/VerifyRecovery.ps1 -Matrix "$Output/game" -Output "$Output/recovery"
            }
            Game {
                & ./tools/Kne.PlayerProbe/VerifyGame.ps1 -Gpu -Endurance -SampleChurn -Output "$Output/game" -PublishedPlayer "$Output/editor/NativePlayer"
            }
            Reference {
                $env:KNE_VISUAL_REFERENCE="$Output/control"
                $filter='FullyQualifiedName~EditorVisualReferenceTests|FullyQualifiedName~AccessibilityUiTests|FullyQualifiedName~AccessibilityPresentationTests|FullyQualifiedName~ScenePreviewUiTests|FullyQualifiedName~CompactParameterWindowsTests'
                dotnet test KNE.Tests/KNE.Tests.csproj -c Release -p:KneLidaraPlaytest=true --filter $filter
                if($LASTEXITCODE -or !(Test-Path "$Output/control")){throw 'WPF reference'}
            }
            {$_ -in 'Cycles','Tabs','Pipes'} {
                $mode='--'+$Route.ToLowerInvariant()
                foreach($api in 'Vulkan','OpenGL'){
                    & "$Output/probe/Kne.EditorRecovery.exe" $api "$Output/$Route/$api" KNE.Tests/Compatibility/Fixtures $mode
                    if($LASTEXITCODE){throw "Preview cycles $api"}
                }
            }
            Pan {
                foreach($api in 'Vulkan','OpenGL'){
                    foreach($width in 1100,1500){
                        & "$Output/probe/Kne.EditorRecovery.exe" $api "$Output/pan/$width" KNE.Tests/Compatibility/Fixtures --offscreen $width 2
                        if($LASTEXITCODE){throw "$api $width"}
                    }
                }
            }
            Layers {
                $probe="$Output/probe/Kne.EditorRecovery.exe"
                foreach($api in 'Vulkan','OpenGL'){
                    foreach($dpi in 100,125,150,200){
                        foreach($w in 1100,1500){
                            & $probe $api "$Output/layers/$dpi-$w" KNE.Tests/Compatibility/Fixtures --visual $w $dpi
                            if($LASTEXITCODE){throw "$api $w $dpi"}
                        }
                    }
                }
            }
        }
    } *> "$Output/$Route.log"
}catch{
    $_ | Out-String >> "$Output/$Route.log"
    $_.ScriptStackTrace >> "$Output/$Route.log"
    exit 1
}

# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.2
param([Parameter(Mandatory)][string]$Output,
    [ValidateSet('framework_dependent','single_file','self_contained','portable','msix')]
    [string[]]$Modes=@('framework_dependent','single_file','self_contained','portable','msix'))
$ErrorActionPreference='Stop'
$root=(New-Item -ItemType Directory -Path $Output).FullName
$samples="$PSScriptRoot/../../examples/plugins"
$probe="$PSScriptRoot/../Kne.EditorRecovery/bin/Release/net11.0/Kne.EditorRecovery.dll"
foreach ($mode in $Modes) {
    $project="$root/$mode/E-v2"
    $null=New-Item -ItemType Directory -Path "$root/$mode"
    Copy-Item -LiteralPath "$samples/game" -Destination $project -Recurse
    Copy-Item -Path "$samples/component/*" -Destination "$project/plugins"
    $script="$project/game/scenes/main.krl"
    $source=[IO.File]::ReadAllText($script).Replace("kne_end('menu','')","kne_show_extension('card')`n    kne_end('menu','')")
    [IO.File]::WriteAllText($script,$source)
    $game="$project/engine/game.json"
    $data=Get-Content $game -Raw | ConvertFrom-Json
    $data.auto_save=$true
    $data | ConvertTo-Json | Set-Content $game
    if($mode -in 'single_file','self_contained') {
        Set-Content "$project/engine/security.json" '{"encrypt_scripts":true}'
    }
    Write-Output "building $mode"
    dotnet $probe --sdk-v2-export $project "$root/$mode/out" $mode
    if ($LASTEXITCODE) {throw "Export failed: $mode"}
}

# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.2
# Only use the synthetic games produced by NativeExportTests in this checkout.
param([Parameter(Mandatory)][string]$Evidence,
      [Parameter(Mandatory)][string]$Output,
      [ValidateSet('Vulkan','OpenGL')][string]$Api='OpenGL')
$ErrorActionPreference='Stop'
$Output=(New-Item $Output -ItemType Directory).FullName
$Evidence=(Resolve-Path -LiteralPath $Evidence).Path
$sdk=Join-Path ${env:ProgramFiles(x86)} 'Windows Kits/10/bin'
$makeAppx=Get-ChildItem "$sdk/*/x64/makeappx.exe" | Sort-Object FullName -Descending | Select-Object -First 1
foreach ($mode in 'framework_dependent','portable','self_contained','single_file','msix') {
    $source=Join-Path $Evidence $mode
    $game=Join-Path $Output "$mode-game"
    $id=(Get-Content -LiteralPath "$source/.kne-build.json" -Raw | ConvertFrom-Json).GameId
    if ($id -notmatch '^[a-f0-9]{32}$') { throw 'Unexpected build ID' }
    $name=(Get-ChildItem "$source/game/kne-compat-C-*.exe").Name
    if ($mode -eq 'single_file') {
        $null=New-Item $game -ItemType Directory
        Copy-Item -LiteralPath "$source/game/$name" -Destination $game
    } elseif ($mode -eq 'msix') {
        $package=(Get-ChildItem "$source/*.msix").FullName
        & $makeAppx.FullName unpack /p $package /d $game > "$Output/unpack.log"
        if ($LASTEXITCODE) { throw 'MakeAppx unpack failed' }
    } else {
        [IO.Compression.ZipFile]::ExtractToDirectory((Get-ChildItem "$source/*.zip").FullName,$game)
    }
    $expected=Get-Content -LiteralPath "$source/expected-saves.txt"
    $saves=if ($expected -eq 'local') { "$game/saves" } elseif ($expected -eq $id) {
        "$env:LOCALAPPDATA/KNE/games/$id/saves"
    } else { throw "Unknown save policy $expected" }
    $slot="$saves/auto.json"
    $before=if (Test-Path $slot) { (Get-Item $slot).LastWriteTimeUtc } else { [DateTime]::MinValue }
    & "$PSScriptRoot/VerifyPlayerRoutes.ps1" -Output "$Output/$mode" -Api $Api -Player "$game/$name"
    if ((Get-Item $slot).LastWriteTimeUtc -le $before -or !(Select-String -LiteralPath $slot -Pattern "kne-game:$id" -SimpleMatch -Quiet)) {
        throw "$mode did not refresh its own slot"
    }
    Write-Output "verified $mode $Api slot $expected"
}

# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Directory)
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath $Directory).Path
foreach ($role in 'KNE','NativePlayer/KNE.Player.Native') {
    $base=Join-Path $root $role
    foreach($suffix in '.exe','.dll','.runtimeconfig.json','.deps.json') {
        if (!(Test-Path -LiteralPath ($base+$suffix) -PathType Leaf)) { throw "Missing $role$suffix" }
    }
    $options=(Get-Content -LiteralPath "$base.runtimeconfig.json" -Raw | ConvertFrom-Json).runtimeOptions
    $frameworks=@($options.includedFrameworks.name)
    if($frameworks.Count -ne 1 -or $frameworks[0] -ne 'Microsoft.NETCore.App') {
        throw "$role must be self-contained with only Microsoft.NETCore.App"
    }
    $deps=Get-Content -LiteralPath "$base.deps.json" -Raw
    if($deps -match 'Microsoft.WindowsDesktop|PresentationFramework|PresentationCore|AvalonEdit|KNE\.Tests/|Kne\.EditorProbe/') {
        throw "Unexpected desktop or test dependency in $role"
    }
}
foreach($file in 'KNE.Editor.Sdl.dll','KNE.Editor.UI.dll','Lidara.UI.Core.dll','SDL3.dll','Lidara.UI.LICENSE.txt') {
    if (!(Test-Path -LiteralPath (Join-Path $root $file) -PathType Leaf)) { throw "Missing $file" }
}
# WindowsBase.dll is a facade in the .NET runtime pack. Reject actual WPF
# files even when they were copied as content and never entered deps.json.
$extra=Get-ChildItem -LiteralPath $root -File -Recurse | Where-Object Name -Match '^(PresentationFramework|PresentationCore|wpfgfx|ICSharpCode\.AvalonEdit|KNE\.Tests|Kne\.EditorProbe)'
if($extra) {throw "Unexpected content in package $($extra.FullName)"}
Write-Output 'Lidara.UI editor and native player package verified.'

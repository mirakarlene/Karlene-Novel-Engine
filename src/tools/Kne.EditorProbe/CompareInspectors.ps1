# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Editor,
    [string]$Output = "$PSScriptRoot/../../artifacts/inspectors",
    [switch]$NoBuild
)

$ErrorActionPreference = 'Stop'
$previous = $env:KNE_INSPECTOR_AUDIT
$previousEditor = $env:KNE_AUDIT_EDITOR
try {
    # Never reuse stale graphs if one of the test filters stops matching.
    $dll = [IO.Path]::ChangeExtension((Resolve-Path -LiteralPath $Editor).Path, '.dll')
    $env:KNE_AUDIT_EDITOR = (Resolve-Path -LiteralPath $dll).Path
    $run = Join-Path $Output ([guid]::NewGuid().ToString('N'))
    $env:KNE_INSPECTOR_AUDIT = (New-Item -ItemType Directory -Path $run).FullName
    Write-Host "Inspector audit: $env:KNE_INSPECTOR_AUDIT"

    # KNE.dll is the entry assembly of both editors. Keep the two hosts apart.
    $options = @('-c','Release')
    if ($NoBuild) { $options += '--no-build' }
    dotnet test "$PSScriptRoot/../../KNE.Tests/KNE.Tests.csproj" @options --filter FullyQualifiedName~InspectorReferenceTests
    if ($LASTEXITCODE -or !(Test-Path -LiteralPath "$run/module.vlua.json")) { throw 'WPF reference failed' }
    dotnet test "$PSScriptRoot/Kne.EditorProbe.csproj" @options --filter FullyQualifiedName~InspectorAuditTests
    if ($LASTEXITCODE -or !(Test-Path -LiteralPath "$run/inspectors.json")) { throw 'Inspector comparison failed' }

    $entries = Get-Content -LiteralPath "$run/inspectors.json" -Raw -Encoding utf8 | ConvertFrom-Json
    $entries | Group-Object File,Group | Select-Object Name,Count
}
finally {
    $env:KNE_INSPECTOR_AUDIT = $previous
    $env:KNE_AUDIT_EDITOR = $previousEditor
}

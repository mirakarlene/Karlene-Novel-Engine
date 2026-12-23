# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Run in a separate PowerShell 7 process. No window, SDL or GPU required.
[CmdletBinding()]
param([switch]$Live)
$ErrorActionPreference = 'Stop'
if ($Live -and !$IsWindows) { throw 'Live project sessions require the Windows host' }
$src = (Resolve-Path "$PSScriptRoot/../..").Path
$out = (New-Item -ItemType Directory "$src/artifacts/frames/$([guid]::NewGuid().ToString('N'))").FullName
if ($env:KNE_FRAME_CAPTURE) { throw 'Use an isolated shell' }
"Results in $out"

function Invoke-FrameSuite($project, $label, $required, $filters) {
    dotnet test $project -c Release --results-directory $out --logger "trx;LogFileName=$label.trx" @filters
    if ($LASTEXITCODE) { throw "Failed $label" }
    [xml]$result = Get-Content "$out/$label.trx" -Raw
    $c = $result.TestRun.ResultSummary.Counters
    if ($c.passed -ne $c.total -or [int]$c.total -lt $required) { throw "Incomplete $label" }
    if ($label -ne 'host' -and !($result.TestRun.Results.UnitTestResult.testName -match 'PlayerAndPreviewMatchEveryFullFrameAtBothSizes')) {
        throw 'Missing full scene'
    }
}

Push-Location $src
try {
    Invoke-FrameSuite "$PSScriptRoot/Tests" portable 71 @()
    # Inject a forbidden project declaration and an actual local assembly
    # independently. A compiler failure alone does not prove the graph guard ran.
    $probe = "$out/Probe.targets"
    $backends = 'KNE.Graphics.Sdl','KNE.Graphics.Typography','KNE.Graphics.Backends','KNE.Graphics.Vulkan','KNE.Graphics.OpenGL'
    foreach ($module in @('KNE.Graphics.Abstractions','KNE.Rendering') + $backends) {
        $guard = if ($module -in $backends) { 'KNE6201' } else { 'KNE6102' }
        dotnet build "$module/$module.csproj" -c Release
        if ($LASTEXITCODE) { throw "Module build failed: $module" }
        foreach ($kind in 'project','assembly') {
            $entry = if ($kind -eq 'project') {
                '<ProjectReference Include="../KNE.Core/KNE.Core.csproj" ReferenceOutputAssembly="false" />'
            } else {
                '<Reference Include="KNE.Plugins.Contracts"><HintPath>../KNE.Plugins.Contracts/bin/Release/net11.0/KNE.Plugins.Contracts.dll</HintPath></Reference>'
            }
            "<Project><ItemGroup Condition=`"'`$(MSBuildProjectName)' == '$module'`">$entry</ItemGroup></Project>" | Set-Content $probe
            $log = "$out/$module-$kind.log"
            dotnet build "$module/$module.csproj" -c Release --no-restore "-p:CustomAfterMicrosoftCommonTargets=$probe" *> $log
            if (!$LASTEXITCODE -or !(Select-String -Path $log -SimpleMatch $guard)) { throw "Guard failed: $log" }
            "Rejected $module / $kind"
        }
    }

    if ($Live) {
        $env:KNE_FRAME_CAPTURE = $out
        Invoke-FrameSuite KNE.Tests/KNE.Tests.csproj host 1 @('--filter','FullyQualifiedName~FrameSessionTests')
        if (!(Test-Path "$out/sessions.json")) { throw 'No live records' }
        Invoke-FrameSuite "$PSScriptRoot/Tests" live 71 @()
    }
} finally {
    if ($Live) { Remove-Item Env:KNE_FRAME_CAPTURE -ErrorAction SilentlyContinue }
    Pop-Location
}

# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Run in a separate pwsh process. The source checkout, benchmark driver and
# timed binaries never receive the deterministic shader and backdrop clocks.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Output,
    [string]$Revision = 'ef4134f'
)
$ErrorActionPreference = 'Stop'
if ($env:KNE_PHASE3_CAPTURE -or $env:KNE_PHASE4_CAPTURE) { throw 'Reference update mode is unsafe here.' }
$repo = (Resolve-Path "$PSScriptRoot/../../..").Path
$sha = git -C $repo rev-parse --verify --end-of-options "$Revision^{commit}"
if ($LASTEXITCODE) { throw 'Unknown revision' }
$dir = (New-Item -ItemType Directory -Path $Output).FullName
git -C $repo archive --format=zip "--output=$dir/source.zip" $sha src LICENSE LICENSE-EXCEPTION
if ($LASTEXITCODE) { throw 'Archive failed' }
[IO.Compression.ZipFile]::ExtractToDirectory("$dir/source.zip", "$dir/tree")
$src = "$dir/tree/src"
function Set-ProbeAnchor([string]$file, [string]$anchor, [string]$replacement) {
    $text = [IO.File]::ReadAllText($file)
    if ($text.IndexOf($anchor) -lt 0 -or $text.IndexOf($anchor) -ne $text.LastIndexOf($anchor)) {
        throw "Unexpected source layout in $file at $anchor"
    }
    [IO.File]::WriteAllText($file, $text.Replace($anchor, $replacement))
}

# The WPF timeline must still drive layout, transitions and GPU publication.
# Only the authored effect time and the independent decorative phase are fixed.
$file = "$src/KNE/Rendering/SceneShaderPresenter.cs"
$anchor = 'internal long RenderCount { get; private set; }'
Set-ProbeAnchor $file $anchor @"
$anchor
    internal float ReferenceSeconds { get; set; }
    internal float? PublishedSeconds { get; private set; }
    internal string? ReferenceBackend { get; private set; }
"@
Set-ProbeAnchor $file 'float seconds = (float)clock.Elapsed.TotalSeconds;' 'float seconds = ReferenceSeconds;'
Set-ProbeAnchor $file 'presented = result.SharedOutput ?' 'ReferenceBackend = result.Backend; presented = result.SharedOutput ?'
Set-ProbeAnchor $file 'RenderCount++; surface.RenderedRevision' 'PublishedSeconds = seconds; RenderCount++; surface.RenderedRevision'
Set-ProbeAnchor "$src/KNE/Rendering/AnimatedBackground.cs" 'Phase = (Phase + Math.Min(.05, seconds) * Math.Tau * theme.AnimationSpeed / 12) % Math.Tau;' 'Phase = 0;'
# Record menu controls at rest, independently of staggered entrance times.
Set-ProbeAnchor "$src/KNE/Player/GameWindow.Screens.cs" 'ScreenRenderer.Animate(view, element, preferences.Animate && project.Engine.Theme.AnimationEnabled);' 'ScreenRenderer.Animate(view, element, false);'
Copy-Item "$PSScriptRoot/SceneCapture.cs.txt" "$src/KNE.Tests/SceneCapture.cs"

$env:KNE_GPU_TEST = '1'
$env:KNE_TEST_PROFILE = 'GPU'
Push-Location $src
try {
    dotnet build KNE.Tests/KNE.Tests.csproj -c Release *> "$dir/build.log"
    if ($LASTEXITCODE) { throw "See $dir/build.log" }
    foreach ($side in 'first','repeat') {
        $env:KNE_SCENE_OUTPUT = (New-Item -ItemType Directory "$dir/$side").FullName
        dotnet test KNE.Tests/KNE.Tests.csproj -c Release --no-build --filter 'FullyQualifiedName=KNE.Tests.Phase5.SceneCapture.Capture' `
            --results-directory $dir --logger "trx;LogFileName=$side.trx" *> "$dir/$side.log"
        if ($LASTEXITCODE) { throw "See $dir/$side.log" }
        [xml]$result = Get-Content "$dir/$side.trx" -Raw
        $counts = $result.TestRun.ResultSummary.Counters
        if ($counts.total -ne 4 -or $counts.passed -ne 4) { throw "Incomplete capture $side" }
        "$side $sha captured"
    }
} finally { Pop-Location }

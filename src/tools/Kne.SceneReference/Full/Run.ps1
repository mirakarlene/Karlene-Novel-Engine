# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# PowerShell 7, Windows x64. Keep instrumentation outside the checkout.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output, [string]$Revision='1faf3f7',
      [ValidateSet('reference','timing','replay')][string]$Mode='reference', [switch]$BuildOnly)
$ErrorActionPreference = 'Stop'
if (!$IsWindows -or $env:KNE_PHASE3_CAPTURE -or $env:KNE_PHASE4_CAPTURE -or $env:DOTNET_STARTUP_HOOKS) { throw 'Use an isolated Windows shell' }
$dir = (New-Item -ItemType Directory -Path $Output).FullName
$repo = (Resolve-Path "$PSScriptRoot/../../../..").Path
$sha = git -C $repo rev-parse --verify --end-of-options "$Revision^{commit}"
if ($LASTEXITCODE) { throw 'Revision' }
git -C $repo archive --format=zip "--output=$dir/source.zip" $sha src LICENSE LICENSE-EXCEPTION
if ($LASTEXITCODE) { throw 'Archive' }
[IO.Compression.ZipFile]::ExtractToDirectory("$dir/source.zip","$dir/tree")
$src = "$dir/tree/src"
function Set-Anchor($file,$anchor,$replacement) {
    $text = [IO.File]::ReadAllText("$src/KNE/$file")
    if ($text.IndexOf($anchor) -lt 0 -or $text.IndexOf($anchor) -ne $text.LastIndexOf($anchor)) { throw "Anchor $file $anchor" }
    [IO.File]::WriteAllText("$src/KNE/$file",$text.Replace($anchor,$replacement))
}
if ($Mode -eq 'reference') {
    # Never compile these hooks into the timed build. The frame loop, pixel
    # transforms and shader pipeline are still the ones under test.
    $shader = 'Rendering/SceneShaderPresenter.cs'
    $anchor = 'internal long RenderCount { get; private set; }'
    Set-Anchor $shader $anchor "$anchor internal float ReferenceTime; internal float? PublishedTime; internal string? PublishedApi;"
    Set-Anchor $shader 'float seconds = (float)clock.Elapsed.TotalSeconds;' 'float seconds = ReferenceTime;'
    Set-Anchor $shader 'presented = result.SharedOutput ?' 'PublishedApi = result.Backend; presented = result.SharedOutput ?'
    Set-Anchor $shader 'RenderCount++; surface.RenderedRevision' 'PublishedTime = seconds; RenderCount++; surface.RenderedRevision'
    Set-Anchor 'Rendering/AnimatedBackground.cs' 'Phase = (Phase + Math.Min(.05, seconds) * Math.Tau * theme.AnimationSpeed / 12) % Math.Tau;' 'Phase = 0;'
    Set-Anchor 'Player/GameWindow.Screens.cs' 'ScreenRenderer.Animate(view, element, preferences.Animate && project.Engine.Theme.AnimationEnabled);' 'ScreenRenderer.Animate(view, element, false);'
    Set-Anchor 'Runtime/LuaRuntime.cs' 'private int seed = Random.Shared.Next(1, int.MaxValue);' 'private int seed = 1729;'
    # Script screens animate independently of the menu. Take the final pose
    # even when reloading a checkpoint starts the camera tween again.
    Set-Anchor 'Player/GameWindow.BlockEffects.cs' 'ScreenRenderer.Animate(view, element, preferences.Animate && project.Engine.Theme.AnimationEnabled);' 'ScreenRenderer.Animate(view, element, false);'
    Set-Anchor 'Rendering/SceneEffectsPresenter.cs' 'if (animate && seconds > 0) target.BeginAnimation' 'animate = false; if (animate && seconds > 0) target.BeginAnimation'
    $tx = 'Rendering/SceneTransitionPresenter.cs'
    Set-Anchor $tx 'private static async Task PlayFramesAsync(' 'internal static Action<Grid,double>? Sample; internal static async Task PlayFramesAsync('
    Set-Anchor $tx 'double progress = Math.Min(1, watch.Elapsed.TotalSeconds / settings.Duration);' 'double progress = Sample == null ? Math.Min(1, watch.Elapsed.TotalSeconds / settings.Duration) : sampleIndex++ / (settings.Kind is "hpunch" or "vpunch" ? 8d : 4d);'
    Set-Anchor $tx 'if (settings.Kind == "pixellate") RenderOptions' 'int sampleIndex = 0; if (settings.Kind == "pixellate") RenderOptions'
    Set-Anchor $tx "`n                if (progress >= 1) break;" "`n                Sample?.Invoke(root, progress); if (progress >= 1) break;"
}
$test = "$src/KNE.Tests"
$code = [IO.File]::ReadAllText("$PSScriptRoot/FullCapture.cs.txt")
if ($Mode -eq 'reference') { $code = "#define FULL_REFERENCE`n$code" }
[IO.File]::WriteAllText("$test/FullCapture.cs",$code)
Copy-Item "$src/tools/Kne.Baseline/GpuMemory.cs" "$test/GpuMemory.cs"
$env:KNE_GPU_TEST = '1'
$env:KNE_TEST_PROFILE = 'GPU'
$env:KNE_FULL_INPUT = (New-Item -ItemType Directory "$dir/input").FullName
foreach ($file in 'lines.kneshader','main.krl') { Copy-Item "$PSScriptRoot/$file" $env:KNE_FULL_INPUT }
Copy-Item "$PSScriptRoot/Observation.cs.txt" "$test/FullObservation.cs"
if ($Mode -eq 'timing') {
    $driver = "$src/tools/Kne.Baseline"
    pwsh -NoProfile -File "$driver/Build.ps1" *> "$dir/observer.log"
    if ($LASTEXITCODE) { throw "See $dir/observer.log" }
    Copy-Item "$driver/bin/Release/net11.0-windows/Observe.exe" $env:KNE_FULL_INPUT
}
$Mode | Set-Content "$dir/mode.txt"
if ($Mode -eq 'reference') {
    Copy-Item "$PSScriptRoot/Controls.cs.txt" "$test/FullControls.cs"
    foreach ($inputName in 'animated.kneshader','nested.kneshader') {
        Copy-Item "$test/Phase2/Inputs/$inputName" $env:KNE_FULL_INPUT
    }
}
if ($Mode -eq 'replay') {
    Copy-Item "$PSScriptRoot/../../../../docs/architecture/phase-6/references/1280/session.json" $env:KNE_FULL_INPUT
    Copy-Item "$PSScriptRoot/ReplayWindow.cs.txt" "$test/ReplayWindow.cs"
    [IO.File]::WriteAllText("$test/FullCapture.cs","#define FULL_REPLAY`n$code")
}
$sha | Set-Content "$dir/sha.txt"
Push-Location $src
try {
    dotnet build KNE.Tests/KNE.Tests.csproj -c Release *> "$dir/build.log"
    if ($LASTEXITCODE) { Get-Content "$dir/build.log" | Select-String 'error ' | Select-Object -First 4; throw "See $dir/build.log" }
    if (!$BuildOnly) { & "$PSScriptRoot/Collect.ps1" -Root $dir -Mode $Mode }
} finally { Pop-Location }

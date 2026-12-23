# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Run in a fresh PowerShell 7 process on an interactive Windows x64 desktop.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output, [switch]$RequireWpfMatch, [switch]$RequireWpfTextMatch, [string]$SdkBin = "$env:VULKAN_SDK/Bin")
$ErrorActionPreference = 'Stop'
if (!$IsWindows -or [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'X64') { throw 'Windows x64 required' }
if (Test-Path -LiteralPath $Output) { throw 'Choose a new directory' }
if ($env:VK_INSTANCE_LAYERS -or $env:VK_LOADER_LAYERS_ENABLE) { throw 'Remove forced Vulkan layers for timing' }
$root = (New-Item -ItemType Directory -Path $Output).FullName
$observer = (Resolve-Path "$PSScriptRoot/../../Kne.Baseline/bin/Release/net11.0-windows/Observe.exe").Path
$layer = Get-Content "$SdkBin/VkLayer_khronos_validation.json" -Raw | ConvertFrom-Json
"SDK layer $($layer.layer.api_version), .NET $(dotnet --version)" | Set-Content "$root/version.txt"
foreach ($s in 'vert','frag') {
    & "$SdkBin/glslangValidator.exe" -V "$PSScriptRoot/Scene.$s" -o "$root/$s.spv"
    if ($LASTEXITCODE) { throw "GLSL $s" }
    & "$SdkBin/spirv-val.exe" --target-env vulkan1.0 "$root/$s.spv"
    if ($LASTEXITCODE) { throw "SPIR-V $s" }
}
dotnet build "$PSScriptRoot/Kne.GraphicsPrototype.WindowProbe.csproj" -c Release
if ($LASTEXITCODE) { throw 'Build failed' }

# Validation is explicit at instance creation. Its settings and the layer
# search path exist only in the two child processes used for correctness.
$probe = "$PSScriptRoot/bin/Release/net11.0/Kne.GraphicsPrototype.WindowProbe.dll"
foreach ($mode in 'sdr','gl','vk','gl-time','vk-time') {
    $measure = $mode.EndsWith('-time')
    $gl = $mode.StartsWith('gl')
    $operation = if ($measure) { 'measure' } elseif ($mode -eq 'sdr') { 'sdr' } else { 'verify' }
    $info = [Diagnostics.ProcessStartInfo]::new((Get-Command dotnet).Source)
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $info.ArgumentList.Add($probe)
    $info.ArgumentList.Add($(if ($gl) { 'text-gl' } else { 'text-vk' }))
    $info.ArgumentList.Add($operation)
    if (!$gl) { $info.ArgumentList.Add($root) }
    $info.ArgumentList.Add("$root/$mode")
    if (!$measure) { $info.ArgumentList.Add($observer) }
    $validate = !$gl -and !$measure
    if ($validate) {
        $info.Environment['VK_LAYER_PATH'] = (Resolve-Path $SdkBin).Path
        $info.Environment['VK_LAYER_VALIDATE_SYNC'] = '1'
        $info.Environment['VK_LAYER_DEBUG_ACTION'] = 'VK_DBG_LAYER_ACTION_LOG_MSG'
        $info.Environment['VK_LAYER_LOG_FILENAME'] = 'stdout'
        $info.Environment['VK_LAYER_REPORT_FLAGS'] = 'warn,error,perf,info'
    }
    $process = [Diagnostics.Process]::Start($info)
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        if (!$process.WaitForExit(60000)) { $process.Kill($true); $process.WaitForExit() }
        $log = $stdout.GetAwaiter().GetResult() + $stderr.GetAwaiter().GetResult()
        $log.TrimEnd() | Set-Content "$root/$mode.txt"
        if ($process.ExitCode -ne 0 -or $log -match 'Validation (Error|Warning|Performance)|VUID-|SYNC-HAZARD') {
            throw "$mode failed, see $mode.txt"
        }
        if ($validate -and ($log -notmatch 'Synchronization' -or $log -notmatch 'controls samples=ok')) {
            throw "Incomplete validation for $mode"
        }
        if ($gl -and $log -notmatch 'vulkan-1.dll loaded=False') { throw 'Unexpected Vulkan dependency' }
        if (!$gl -and $log -notmatch 'targets=2 layout=ColorAttachmentOptimal changed=False') { throw 'Vulkan handoff' }
        if (!$measure) {
            foreach ($frame in 'resumed','other-slot') {
                if ((Get-FileHash "$root/$mode/$frame.png").Hash -ne (Get-FileHash "$root/$mode/dialogue.png").Hash) {
                    throw "$mode $frame changed after native drawing"
                }
            }
        }
        if ($measure -and ($log -match 'CURRENT-VALIDATION' -or $log -notmatch 'readback=False' -or $log -notmatch 'calls=300 ')) {
            throw 'Invalid measurement mode'
        }
    } finally {
        # ReadToEndAsync leaves the two redirected readers owned by the caller.
        # Release their pipe handles before measuring the supervising process.
        $process.StandardOutput.Dispose()
        $process.StandardError.Dispose()
        $process.Dispose()
    }
}

# The two Vulkan presentation formats must have identical pixels before
# display conversion. Compare GL separately with a one-code-value tolerance.
foreach ($file in 'input.json','glyphs.json','controls.png','dialogue.png','typography.png','projected.png') {
    if ((Get-FileHash "$root/vk/$file").Hash -ne (Get-FileHash "$root/sdr/$file").Hash) { throw "SDR $file" }
}
dotnet $probe compare "$root/vk" "$root/gl" "$root/diff" | Tee-Object "$root/diff.txt"
if ($LASTEXITCODE) { throw 'GPU parity failed' }
# Equal source pixels do not imply equal post-composition luminance.
# Keep the separate SDR diagnostic even if its output misses the white level.
& "$PSScriptRoot/Test-ColorRamp.ps1" -Root $root -Linear vk -Report ramp.csv

$glyphs = Get-Content "$root/vk/glyphs.json" -Raw | ConvertFrom-Json
if ('RightToLeft' -notin $glyphs.direction -or 'SEGUISYM.TTF' -notin $glyphs.file -or
    [string][char]0xfffd -notin $glyphs.value -or 2 -notin $glyphs.row) { throw 'Typography coverage' }
$reveal = @($glyphs | Where-Object Start -eq 3 | ForEach-Object { $_.glyphs })
if ($reveal.Count -ne 1 -or $reveal[0] -eq 0) { throw 'Cluster reveal' }
$glyphs.file | Sort-Object -Unique | ForEach-Object {
    "$_ $((Get-FileHash (Join-Path ([Environment]::GetFolderPath('Fonts')) $_)).Hash)"
} | Set-Content "$root/fonts.txt"

# Keep legacy parity distinct from Vulkan vs GL. Do not mask edges or
# accept a failure to decode a capture as a normal visual discrepancy.
$reference = "$PSScriptRoot/../../../../docs/architecture/phase-5/references/C-1280"
$mismatch = $false
foreach ($api in 'vk','gl') {
    $times = @(Import-Csv "$root/$api-time/present-ms.csv")
    if ($times.Count -ne 300) { throw 'Missing timing samples' }
    $ms = @($times | ForEach-Object { [double]$_.total } | Sort-Object)
    "$api ms p50=$($ms[149]) p95=$($ms[284])"
    dotnet $probe compare-wpf $reference "$root/$api" "$root/wpf-$api" | Tee-Object "$root/wpf-$api.txt"
    if ($LASTEXITCODE) {
        if ($LASTEXITCODE -ne 1 -or (Get-Content "$root/wpf-$api.txt" -Raw) -notmatch 'above1=[1-9]') { throw 'WPF audit failed' }
        $mismatch = $true
        Write-Warning "$api differs from WPF, see wpf-$api/projected-diff.png"
    }
    # Keep the dialogue regression check independent of known differences
    # on rounded controls. The full-frame gate still counts every pixel.
    if ($RequireWpfTextMatch) {
        $areas = Import-Csv "$root/wpf-$api/areas.csv"
        foreach ($name in 'SpeakerText','DialogueText') {
            $area = @($areas | Where-Object region -eq $name)
            if ($area.Count -ne 1 -or [int]$area[0].pixels -lt 1 -or
                $area[0].above1 -ne '0' -or [int]$area[0].max -gt 1) {
                throw "$api WPF text mismatch in $name"
            }
        }
    }
}
if ($mismatch -and $RequireWpfMatch) { exit 3 }
exit 0

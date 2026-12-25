# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Run in a fresh PowerShell 7 process on an interactive Windows x64 desktop.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output, [switch]$RequireWpfMatch, [switch]$VerifyOnly, [string]$SdkBin = "$env:VULKAN_SDK/Bin")
$ErrorActionPreference = 'Stop'
if (!$IsWindows -or [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'X64') { throw 'Windows x64 required' }
if (Test-Path -LiteralPath $Output) { throw 'Choose a new directory' }
if ($env:VK_INSTANCE_LAYERS -or $env:VK_LOADER_LAYERS_ENABLE) { throw 'Remove forced Vulkan layers for timing' }
$root = (New-Item -ItemType Directory -Path $Output).FullName
$observer = (Resolve-Path "$PSScriptRoot/../../Kne.Baseline/bin/Release/net11.0-windows/Observe.exe").Path
$layer = Get-Content "$SdkBin/VkLayer_khronos_validation.json" -Raw | ConvertFrom-Json
"SDK layer $($layer.layer.api_version), .NET $(dotnet --version)" | Set-Content "$root/version.txt"
$probe = "$PSScriptRoot/bin/Release/net11.0/Kne.GraphicsPrototype.WindowProbe.dll"
dotnet build "$PSScriptRoot/Kne.GraphicsPrototype.WindowProbe.csproj" -c Release
if ($LASTEXITCODE) { throw 'Build failed' }
dotnet $probe emit-effects "$root/Scene.frag"
if ($LASTEXITCODE) { throw 'Graph compiler' }
foreach ($s in 'vert','frag') {
    $source = if ($s -eq 'vert') { "$PSScriptRoot/../../../KNE.Graphics.Output/Shaders/Scene.vert" } else { "$root/Scene.frag" }
    & "$SdkBin/glslangValidator.exe" -V $source -o "$root/$s.spv"
    if ($LASTEXITCODE) { throw "GLSL $s" }
    & "$SdkBin/spirv-val.exe" --target-env vulkan1.0 "$root/$s.spv"
    if ($LASTEXITCODE) { throw "SPIR-V $s" }
}

# Keep the WGC observer out of the rendering process. Verify with
# synchronous diagnostic captures, measure in fresh processes without them.
function Invoke-Motion([string]$api, [string]$operation) {
    $mode = "$operation-$api"
    $gl = $api -eq 'gl'
    $validate = !$gl -and $operation -eq 'verify'
    $info = [Diagnostics.ProcessStartInfo]::new((Get-Command dotnet).Source)
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $info.ArgumentList.Add($probe)
    $info.ArgumentList.Add($(if ($gl) { 'motion-gl' } else { 'motion-vk' }))
    $info.ArgumentList.Add($operation)
    if (!$gl) { $info.ArgumentList.Add($root) }
    $info.ArgumentList.Add("$root/$mode")
    if ($operation -in "first","run") { $info.ArgumentList.Add($observer) }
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
        if ($validate -and ($log -notmatch 'Synchronization' -or $log -notmatch 'Cmotion-menu samples=ok')) {
            throw "Incomplete validation for $mode"
        }
        if ($gl -and $log -notmatch 'vulkan-1.dll loaded=False') { throw 'Unexpected Vulkan dependency' }
        if (!$gl -and $log -notmatch 'targets=2 layout=ColorAttachmentOptimal changed=False') { throw 'Vulkan handoff' }
        if ($operation -eq 'verify') {
            if ($log -notmatch 'hostReadbacks=10 ' -or $log -notmatch 'reads=6 frames=10') { throw 'Diagnostic coverage' }
        } elseif ($log -notmatch 'hostReadbacks=0 ' -or $log -notmatch 'readback=False' -or
            $log -match 'CURRENT-VALIDATION' -or $log -notmatch 'Cmotion reads=3 ') { throw "Invalid timing $mode" }
    } finally {
        # ReadToEndAsync leaves the two redirected readers owned by the caller.
        # Release their pipe handles before measuring the supervising process.
        $process.StandardOutput.Dispose()
        $process.StandardError.Dispose()
        $process.Dispose()
    }
}

# A deterministic pixel audit can be repeated without manufacturing
# timing samples. The default still requires the complete timed matrix.
$operations = if ($VerifyOnly) { 'verify' } else { 'verify','first','run','bare' }
foreach ($operation in $operations) {
    foreach ($api in 'vk','gl') { Invoke-Motion $api $operation }
    foreach ($file in 'input.json','glyphs.json') {
        if ((Get-FileHash "$root/$operation-vk/$file").Hash -ne (Get-FileHash "$root/$operation-gl/$file").Hash) {
            throw "$operation different $file"
        }
    }
    if ($operation -eq 'verify') {
        dotnet $probe compare "$root/verify-vk" "$root/verify-gl" "$root/diff" | Tee-Object "$root/diff.txt"
        if ($LASTEXITCODE) { throw 'GPU parity failed' }
    }
}

$reference = "$PSScriptRoot/../../../../docs/architecture/phase-5/references"
$mismatch = $false
foreach ($api in 'vk','gl') {
    dotnet $probe compare-wpf $reference "$root/verify-$api" "$root/wpf-$api" | Tee-Object "$root/wpf-$api.txt"
    if ($LASTEXITCODE) {
        if ($LASTEXITCODE -ne 1 -or (Get-Content "$root/wpf-$api.txt" -Raw) -notmatch 'above1=[1-9]') { throw 'WPF audit failed' }
        $mismatch = $true
        Write-Warning "$api differs from WPF"
    }
}
if (!$VerifyOnly) {
    & "$PSScriptRoot/Measure-Motion.ps1" -Source $root | Export-Csv "$root/summary.csv"
    Import-Csv "$root/summary.csv" | Format-Table
}
if ($mismatch -and $RequireWpfMatch) { exit 3 }
exit 0

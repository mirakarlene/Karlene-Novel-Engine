# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Run in a fresh PowerShell 7 process on an interactive Windows x64 desktop.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output, [string]$SdkBin = "$env:VULKAN_SDK/Bin")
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
foreach ($mode in 'sdr','gl','verify','measure') {
    $info = [Diagnostics.ProcessStartInfo]::new((Get-Command dotnet).Source)
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $info.ArgumentList.Add("$PSScriptRoot/bin/Release/net11.0/Kne.GraphicsPrototype.WindowProbe.dll")
    if ($mode -eq 'gl') { $info.ArgumentList.Add('ramp-gl') }
    else { foreach ($item in 'scene-vk',$mode,$root) { $info.ArgumentList.Add($item) } }
    $info.ArgumentList.Add("$root/$mode")
    if ($mode -ne 'measure') { $info.ArgumentList.Add($observer) }
    $validate = $mode -in 'sdr','verify'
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
        if ($mode -eq 'measure' -and ($log -match 'CURRENT-VALIDATION' -or $log -notmatch 'readback=False' -or $log -notmatch 'calls=300 ')) {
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

# Compare SDR composition *before* display conversion, then compare colors
# observed by WGC in scRGB. Raw 8-bit HDR captures alone are not comparable.
foreach ($frame in 'controls','dialogue') {
    if ((Get-FileHash "$root/verify/$frame.png").Hash -ne (Get-FileHash "$root/sdr/$frame.png").Hash) {
        throw "$frame differs before display conversion"
    }
}
$white = [double]([regex]::Match((Get-Content "$root/verify.txt" -Raw),'displayWhite=([0-9.]+)').Groups[1].Value)
if ($white -lt 1) { throw 'Missing display white level' }
function ConvertTo-SrgbByte([double]$value) {
    $x = $value / $white
    if ($x -le 0.0031308) { return [math]::Round(255 * 12.92 * $x) }
    return [math]::Round(255 * (1.055 * [math]::Pow($x, 1/2.4) - 0.055))
}
$levels = 0,32,64,96,128,159,191,223,255
$summary = foreach ($mode in 'sdr','gl','verify') {
    $ramp = @(Import-Csv "$root/$mode/linear/display.csv")
    $rgb = @(Import-Csv "$root/$mode/rgb/display.csv")
    if (!$rgb.Count -or !$ramp.Count -or $null -eq $rgb[0].blue) { throw "$mode incomplete capture" }
    # A saturated 8-bit channel may collapse several levels into one.
    # Preserve transitions as observed, without inventing missing samples.
    ($rgb.green | Get-Unique) -join ',' | Set-Content "$root/$mode/green8.txt"
    $previous = $null
    $i = 0
    foreach ($row in $ramp) {
        if ($row.g -eq $previous) { continue }
        $previous = $row.g
        $code = ConvertTo-SrgbByte $row.g
        if ($mode -ne 'sdr' -and ([math]::Abs($code - $levels[$i]) -gt 1 -or
            [math]::Abs((ConvertTo-SrgbByte $row.b) - 255) -gt 1 -or [math]::Abs((ConvertTo-SrgbByte $row.r)) -gt 1)) {
            throw "$mode wrong level $i"
        }
        [pscustomobject]@{mode=$mode;input=$levels[$i];r=$row.r;g=$row.g;b=$row.b;normalizedGreen=$code}
        $i++
    }
    if ($i -ne $levels.Count) { throw "$mode sequence" }
}
$summary | Export-Csv "$root/colors.csv"
$vk = @($summary | Where-Object mode -eq 'verify')
$gl = @($summary | Where-Object mode -eq 'gl')
for ($i = 0; $i -lt $levels.Count; $i++) {
    if ([math]::Abs($vk[$i].normalizedGreen - $gl[$i].normalizedGreen) -gt 1) { throw "GL vs Vulkan at $i" }
}
$times = @(Import-Csv "$root/measure/present-ms.csv")
if ($times.Count -ne 300) { throw 'Missing timing samples' }
foreach ($key in 'total','fence','acquire','recordSubmit','present') {
    $ms = @($times | ForEach-Object { [double]$_.$key } | Sort-Object)
    "$key ms p50=$($ms[149]) p95=$($ms[284])"
}

# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Separate Windows x64 PowerShell 7 process on an interactive desktop.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output, [string]$SdkBin = "$env:VULKAN_SDK/Bin", [switch]$Reverse)
$ErrorActionPreference = 'Stop'
if (Test-Path -LiteralPath $Output) { throw 'Choose a new directory' }
$dir = (New-Item -ItemType Directory -Path $Output).FullName
# Reuse the Vulkan 5.3 validation, including its negative color control.
# Run in a child scope so validation settings never affect timed launches.
& "$PSScriptRoot/Test-Vulkan.ps1" -Output "$dir/reference" -SdkBin $SdkBin
$bin = "$PSScriptRoot/bin/Release/net11.0"
$exe = "$bin/Kne.GraphicsPrototype.WindowProbe.dll"
$observer = (Resolve-Path "$PSScriptRoot/../../Kne.Baseline/bin/Release/net11.0-windows/Observe.exe").Path
$expected = (Get-FileHash "$dir/reference/verify/input.json").Hash
$dotnet = (Get-Command dotnet).Source
$machine = @("Windows $([Environment]::OSVersion.Version)", "SDK $(dotnet --version)", "input $expected")
foreach ($file in $exe,$observer,"$dir/reference/vert.spv","$dir/reference/frag.spv","$bin/runtimes/win-x64/native/SDL3.dll") {
    $machine += "$(Split-Path $file -Leaf) $((Get-FileHash $file).Hash)"
}
$machine | Set-Content "$dir/environment.txt"

function Invoke-SceneProcess([string]$api, [string]$mode, [string]$name) {
    $info = [Diagnostics.ProcessStartInfo]::new($dotnet)
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    foreach ($item in $exe,"scene-$api",$mode) { $info.ArgumentList.Add($item) }
    if ($api -eq 'vk') { $info.ArgumentList.Add("$dir/reference") }
    $info.ArgumentList.Add("$dir/$name")
    if ($mode -eq 'verify') { $info.ArgumentList.Add($observer) }
    $process = [Diagnostics.Process]::Start($info)
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        if (!$process.WaitForExit(60000)) { $process.Kill($true); $process.WaitForExit() }
        $log = $stdout.GetAwaiter().GetResult() + $stderr.GetAwaiter().GetResult()
        $log.TrimEnd() | Set-Content "$dir/$name.txt"
        if ($mode -eq 'missing-fence') {
            if ($process.ExitCode -ne 2 -or $log -notmatch 'GL missing function glFenceSync' -or $log -match 'swap=|calls=') {
                throw 'Missing function was not rejected cleanly'
            }
            return
        }
        if ($process.ExitCode -ne 0 -or $log -match 'CURRENT-VALIDATION|Validation Error') { throw "See $name.txt" }
        if ($api -eq 'gl' -and ($log -notmatch 'GL only' -or $log -notmatch 'swapInterval=1' -or $log -match 'WSI=')) {
            throw "$name not forced GL"
        }
        if ($api -eq 'vk' -and $log -notmatch 'FIFO images=') { throw "$name not forced Vulkan" }
        if ((Get-FileHash "$dir/$name/input.json").Hash -ne $expected) { throw "$name input mismatch" }
        if ($mode -eq 'measure' -and ($log -notmatch 'readback=False' -or $log -notmatch 'calls=300 ')) {
            throw "$name wrong load"
        }
    } finally {
        # ReadToEndAsync leaves the two redirected readers owned by the caller.
        # Release their pipe handles before measuring the supervising process.
        $process.StandardOutput.Dispose()
        $process.StandardError.Dispose()
        $process.Dispose()
    }
}

Invoke-SceneProcess gl missing-fence denied
Invoke-SceneProcess gl verify gl
Invoke-SceneProcess gl verify repeat
foreach ($file in 'dialogue.png','controls.png') {
    if ((Get-FileHash "$dir/gl/$file").Hash -ne (Get-FileHash "$dir/repeat/$file").Hash) { throw "Unstable GL $file" }
}
& $dotnet $exe compare "$dir/reference/verify" "$dir/gl" "$dir/diff" | Tee-Object "$dir/diff.txt"
if ($LASTEXITCODE) { throw 'Raster comparison failed' }

# Compare the actual GL renderer, not just the clear used as a 5.3 reference.
$white = (Get-Content "$dir/gl/input.json" -Raw | ConvertFrom-Json).white
function Get-Srgb([double]$value) {
    $c = $value / $white
    if ($c -le 0.0031308) { return [math]::Round(255 * 12.92 * $c) }
    return [math]::Round(255 * (1.055 * [math]::Pow($c, 1/2.4) - 0.055))
}
$vk = @(Import-Csv "$dir/reference/colors.csv" | Where-Object mode -eq 'verify')
$levels = foreach ($name in 'gl','repeat') {
    $i = 0
    $previous = $null
    foreach ($row in Import-Csv "$dir/$name/linear/display.csv") {
        if ($row.g -eq $previous) { continue }
        $previous = $row.g
        $code = Get-Srgb $row.g
        if ($i -ge 9 -or [math]::Abs($code - [int]$vk[$i].input) -gt 1 -or
            [math]::Abs($code - [int]$vk[$i].normalizedGreen) -gt 1 -or
            [math]::Abs((Get-Srgb $row.b) - 255) -gt 1 -or [math]::Abs((Get-Srgb $row.r)) -gt 1) {
            throw "$name WGC mismatch at $i"
        }
        [pscustomobject]@{run=$name;input=$vk[$i].input;vkLinear=$vk[$i].g;glLinear=$row.g;glCode=$code;vkCode=$vk[$i].normalizedGreen}
        $i++
    }
    if ($i -ne 9) { throw "Missing $name ramp samples" }
}
$levels | Export-Csv "$dir/levels.csv"

# Static C only. Each new process has its own output, resources and warmup.
# Per-round p95 is a nearest-rank statistic; no pooling across launches.
$plan = foreach ($round in 1..5) {
    $apis = if (($round % 2 -eq 1) -xor $Reverse.IsPresent) { 'vk','gl' } else { 'gl','vk' }
    foreach ($kind in 'control','first','repeat') {
        $order = if ($kind -eq 'control') { 'vk','vk' } else { $apis }
        foreach ($index in 0,1) {
            [pscustomobject]@{round=$round;kind=$kind;position=$index;api=$order[$index]}
        }
    }
}
$plan | Export-Csv "$dir/plan.csv"
$summary = foreach ($run in $plan) {
    $name = "$($run.round)-$($run.kind)-$($run.position)-$($run.api)"
    Invoke-SceneProcess $run.api measure $name
    $rows = @(Import-Csv "$dir/$name/present-ms.csv")
    if ($rows.Count -ne 300) { throw "$name bad timing count" }
    $total = @($rows | ForEach-Object { [double]$_.total } | Sort-Object)
    $submit = @($rows | ForEach-Object { [double]$_.recordSubmit } | Sort-Object)
    $present = @($rows | ForEach-Object { [double]$_.present } | Sort-Object)
    [pscustomobject]@{run=$name;p50=$total[149];p95=$total[284];p99=$total[296];max=$total[-1]
        over16=@($total | Where-Object { $_ -gt 16.67 }).Count
        over33=@($total | Where-Object { $_ -gt 33.33 }).Count
        submit95=$submit[284];present95=$present[284]}
    Write-Host "$name p95=$($total[284])"
}
$summary | Export-Csv "$dir/summary.csv"

# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Run in a fresh PowerShell 7 process on an interactive Windows x64 desktop.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output, [string]$SdkBin = "$env:VULKAN_SDK/Bin", [switch]$Observe)
$ErrorActionPreference = 'Stop'
if (!$IsWindows -or [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'X64') { throw 'Windows x64 required' }
if (Test-Path -LiteralPath $Output) { throw 'Choose a new directory' }
if ($env:VK_INSTANCE_LAYERS -or $env:VK_LOADER_LAYERS_ENABLE) { throw 'Remove forced Vulkan layers for timing' }
$root = (New-Item -ItemType Directory -Path $Output).FullName
& "$PSScriptRoot/Build-Probe.ps1" -Root $root -SdkBin $SdkBin
$probe = "$PSScriptRoot/bin/Release/net11.0/Kne.GraphicsPrototype.WindowProbe.dll"

$env:VK_LAYER_PATH = (Resolve-Path $SdkBin).Path
$env:VK_LAYER_VALIDATE_SYNC = '1'
$env:VK_LAYER_DEBUG_ACTION = 'VK_DBG_LAYER_ACTION_LOG_MSG'
$env:VK_LAYER_REPORT_FLAGS = 'warn,error,perf,info'
if ($Observe) {
    $env:KNE_SESSION_OBSERVER = (Resolve-Path "$PSScriptRoot/../../Kne.Baseline/bin/Release/net11.0-windows/Observe.exe").Path
}
$env:KNE_SESSION_PROBE = $root
try {
    dotnet test "$PSScriptRoot/../../../KNE.Tests/KNE.Tests.csproj" -c Release --filter 'FullyQualifiedName~Phase5.GraphicsSessionTests'
    if ($LASTEXITCODE) { throw 'Live transport failed' }
} finally {
    Remove-Item Env:KNE_SESSION_PROBE
    if ($Observe) { Remove-Item Env:KNE_SESSION_OBSERVER }
}

# A skipped test, missing exit confirmation or unrequested fallback must
# fail the script even when the test platform returns a successful exit code.
foreach ($mode in 'vk','gl','auto','reserve') {
    $hostReport = Get-Content "$root/$mode/transport.json" -Raw | ConvertFrom-Json
    $gpu = Get-Content "$root/$mode/session-report.json" -Raw | ConvertFrom-Json
    $expected = switch ($mode) { 'vk' { 'V' } 'gl' { 'O' } 'auto' { 'VVVVO' } 'reserve' { 'VO' } }
    $actual = ($gpu.Attempts | Where-Object Stage -eq 'begin' | ForEach-Object { $_.Api.Substring(0,1) }) -join ''
    if ($actual -ne $expected -or !$gpu.Balanced -or $hostReport.commands -ne 3 -or
        $hostReport.workerCount -ne 1 -or !$hostReport.workerExited -or !$hostReport.clientExited -or
        $gpu.deliveries.Count -ne 3 -or !$gpu.deliveries[-1].menu -or
        ($gpu.deliveries.effects -join ',') -ne 'Clear,None,Clear') { throw "$mode incomplete run" }
    if ((Get-FileHash "$root/$mode/input.json").Hash -ne (Get-FileHash "$root/vk/input.json").Hash) {
        throw "$mode different draw commands"
    }
    "$mode passed"
}
foreach ($mode in 'gl','reserve') {
    dotnet $probe compare-sessions "$root/vk" "$root/$mode" "$root/diff-$mode" | Tee-Object "$root/diff-$mode.txt"
    if ($LASTEXITCODE) { throw "$mode pixel parity failed" }
}

# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Run in a dedicated PowerShell 7 process on an interactive Windows desktop.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output, [string]$SdkBin = "$env:VULKAN_SDK/Bin",
      [switch]$Reverse)
$ErrorActionPreference = 'Stop'
if (!$IsWindows -or [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'X64') { throw 'Windows x64 required' }
if (Test-Path -LiteralPath $Output) { throw 'Choose a new results directory' }
if ($env:VK_INSTANCE_LAYERS -or $env:VK_LOADER_LAYERS_ENABLE -or $env:DOTNET_STARTUP_HOOKS) { throw 'Remove forced layers or hooks' }
if (Get-Process KNE -ErrorAction SilentlyContinue) { throw 'Close KNE before timing' }
$root = (New-Item -ItemType Directory -Path $Output).FullName
$tools = (Resolve-Path "$PSScriptRoot/../..").Path
$src = Split-Path $tools
$driver = "$tools/Kne.Baseline/bin/Release/net11.0-windows"
$probe = "$PSScriptRoot/bin/Release/net11.0/Kne.GraphicsPrototype.WindowProbe.dll"
$ids = @('wpf','vk','gl')
Push-Location $src
try {
    & "$PSScriptRoot/Build-Probe.ps1" -Root $root -SdkBin $SdkBin
    # MSVC's shell changes PATH and the working directory. Keep it in its own process.
    pwsh -NoProfile -File "$tools/Kne.Baseline/Build.ps1"
    if ($LASTEXITCODE) { throw 'Observer build failed' }
    $machine = [ordered]@{
        revision = git rev-parse HEAD
        sdk = dotnet --version
        os = (Get-CimInstance Win32_OperatingSystem).Version
        cpu = (Get-CimInstance Win32_Processor).Name
        adapters = @(Get-CimInstance Win32_VideoController | Select-Object Name,DriverVersion,CurrentHorizontalResolution,CurrentVerticalResolution,CurrentRefreshRate)
        power = powercfg /GETACTIVESCHEME
        reverse = $Reverse.IsPresent
    }
    $machine | ConvertTo-Json -Depth 4 | Set-Content "$root/machine.json"
    & "$driver/Kne.Baseline.exe" "$root/template" Cmotion export 1 10 --prepare
    if ($LASTEXITCODE) { throw 'Cmotion export failed' }
    $game = Join-Path "$root/template" (Get-Content "$root/template/player.txt")
    $binary = Split-Path $game -Leaf
    function Invoke-Client($info, $name) {
        $info.UseShellExecute = $false
        $info.CreateNoWindow = $true
        $info.RedirectStandardOutput = $true
        $info.RedirectStandardError = $true
        $p = [Diagnostics.Process]::Start($info)
        try {
            $stdout = $p.StandardOutput.ReadToEndAsync()
            $stderr = $p.StandardError.ReadToEndAsync()
            if (!$p.WaitForExit(130000)) { $p.Kill($true); $p.WaitForExit(); throw "$name timeout" }
            $log = $stdout.GetAwaiter().GetResult() + $stderr.GetAwaiter().GetResult()
            $log | Set-Content "$name.txt"
            if ($p.ExitCode -or $log -match 'CURRENT-VALIDATION|VUID-|SYNC-HAZARD') { throw "Invalid launch $name" }
        } finally {
            $p.StandardOutput.Dispose()
            $p.StandardError.Dispose()
            $p.Dispose()
        }
        Start-Sleep -Milliseconds 350
    }

    # Reversing the entire triple reverses each of its three pairwise orders.
    # No build, archive extraction or other client runs inside a sample.
    foreach ($round in 1..5) {
        $order = $ids.Clone()
        if (($round % 2 -eq 0) -xor $Reverse.IsPresent) { [array]::Reverse($order) }
        $dir = (New-Item -ItemType Directory -Path "$root/$round").FullName
        Copy-Item -LiteralPath (Split-Path $game) -Destination "$dir/player" -Recurse
        foreach ($api in $order) {
            foreach ($mode in 'first','run') {
                $path = "$dir/$mode-$api"
                "$round $api $mode" | Add-Content "$root/order.txt"
                if ($api -eq 'wpf') {
                    [void](New-Item -ItemType Directory -Path $path)
                    $info = [Diagnostics.ProcessStartInfo]::new("$dir/player/$binary")
                    $info.WorkingDirectory = "$dir/player"
                    $info.Environment['DOTNET_STARTUP_HOOKS'] = "$driver/Kne.Baseline.dll"
                    $info.Environment['KNE_PROBE'] = $path
                    $info.Environment['KNE_PROBE_ID'] = 'Cmotion'
                    $info.Environment['KNE_PROBE_ROLE'] = 'export'
                    $info.Environment['KNE_PROBE_PROJECT'] = "$dir/player/project"
                    $info.Environment['KNE_PROBE_PAIRED'] = '1'
                    $info.Environment['KNE_PROBE_SECONDS'] = if ($mode -eq 'first') { '0' } else { '10' }
                } else {
                    $info = [Diagnostics.ProcessStartInfo]::new((Get-Command dotnet).Source)
                    $info.ArgumentList.Add($probe)
                    $info.ArgumentList.Add("motion-$api")
                    $info.ArgumentList.Add($mode)
                    if ($api -eq 'vk') { $info.ArgumentList.Add($root) }
                    foreach ($arg in $path,"$driver/Observe.exe",'--paired') { $info.ArgumentList.Add($arg) }
                }
                Invoke-Client $info $path
            }
        }
        Write-Host "Round $round finished"
    }
} finally { Pop-Location }
& "$PSScriptRoot/Measure-Cmotion.ps1" -Source $root -Output "$root/report"

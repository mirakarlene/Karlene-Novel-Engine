# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Run in a new PowerShell 7 process on an interactive Windows x64 desktop.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output, [switch]$SampleColor)
$ErrorActionPreference = 'Stop'
if (!$IsWindows -or [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'X64') {
    throw 'Windows x64 is required'
}
if (Test-Path -LiteralPath $Output) { throw 'Choose a new output directory' }
$root = (New-Item -ItemType Directory -Path $Output).FullName
$observer = (Resolve-Path "$PSScriptRoot/../../Kne.Baseline/bin/Release/net11.0-windows/Observe.exe").Path
dotnet build "$PSScriptRoot/Kne.GraphicsPrototype.WindowProbe.csproj" -c Release
if ($LASTEXITCODE) { throw 'Window probe build failed' }
$bin = "$PSScriptRoot/bin/Release/net11.0"
$dotnet = (Get-Command dotnet).Source
$lines = [Collections.Generic.List[string]]::new()
$lines.Add("mode`twindow`tsample`telapsed100ns`thash`tred`tgreen`tblue")
$logs = [Collections.Generic.List[string]]::new()
$logs.Add("Windows $([Environment]::OSVersion.Version), SDK $(dotnet --version)")
foreach ($name in 'SDL3.dll','libSkiaSharp.dll') {
    $logs.Add("$name SHA256 $((Get-FileHash "$bin/runtimes/win-x64/native/$name").Hash)")
}

# Isolate native failures and timeouts by process. A failure must not silently
# replace the requested backend or prevent the other probes from reporting.
$failed = @()
foreach ($mode in 'silk-vk','silk-gl','veldrid-vk','veldrid-gl') {
    $info = [Diagnostics.ProcessStartInfo]::new($dotnet)
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    foreach ($arg in "$bin/Kne.GraphicsPrototype.WindowProbe.dll",$mode,$observer,"$root/$mode") {
        $info.ArgumentList.Add($arg)
    }
    if ($SampleColor -and $mode.StartsWith('silk-')) { $info.ArgumentList.Add('--sample') }
    $process = [Diagnostics.Process]::Start($info)
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        if (!$process.WaitForExit(60000)) {
            $process.Kill($true)
            $process.WaitForExit()
        }
        $log = $stdout.GetAwaiter().GetResult().TrimEnd()
        $errorLog = $stderr.GetAwaiter().GetResult()
        [IO.File]::WriteAllText("$root/$mode.log", "$log`n$errorLog")
        if ($process.ExitCode -ne 0 -or !$log.EndsWith('released=2')) {
            throw "$mode failed with code $($process.ExitCode), see $mode.log"
        }
        $logs.Add($log.ReplaceLineEndings("`n"))
        foreach ($window in 'first','second','survivor') {
            $samples = @(Import-Csv "$root/$mode/$window/display.csv")
            $start = [long]$samples[0].time100ns
            $step = 0
            $i = 0
            foreach ($s in $samples) {
                if ($null -eq $s.blue -or $null -eq $s.green) { throw 'Rebuild Observe.exe with RGB support' }
                $time = [long]$s.time100ns - $start
                if ($time -lt 0) { throw 'Invalid timestamp' }
                if (($step -eq 0 -or $step -eq 2) -and [int]$s.red -lt 50 -and [int]$s.blue -gt 200) { $step++ }
                elseif ($step -eq 1 -and [int]$s.red -gt 200 -and [int]$s.blue -lt 50) { $step++ }
                $lines.Add("$mode`t$window`t$i`t$time`t$($s.hash)`t$($s.red)`t$($s.green)`t$($s.blue)")
                $i++
            }
            if ($step -ne 3) { throw "$mode/$window WGC transition missing" }
        }
        Write-Output "$mode passed"
    } catch {
        $failed += $_.Exception.Message
        Write-Warning $_.Exception.Message
    } finally {
        # ReadToEndAsync leaves the two redirected readers owned by the caller.
        # Release their pipe handles before measuring the supervising process.
        $process.StandardOutput.Dispose()
        $process.StandardError.Dispose()
        $process.Dispose()
    }
}
if ($failed.Count) { throw ($failed -join "`n") }
[IO.File]::WriteAllText("$root/windows.txt", ($logs -join "`n") + "`n")
[IO.File]::WriteAllText("$root/wgc.tsv", ($lines -join "`n") + "`n")

# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Run in a fresh PowerShell 7 process on an interactive Windows x64 desktop.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output, [switch]$Memory, [switch]$ResizePairs, [switch]$Isolated, [switch]$Clients, [switch]$Reopen, [int[]]$Adapters = @(0), [string]$SdkBin = "$env:VULKAN_SDK/Bin",
      [string]$ProbeRoot = $PSScriptRoot)
$ErrorActionPreference = 'Stop'
if (@(@($Memory,$ResizePairs,$Isolated,$Clients,$Reopen) | Where-Object { $_.IsPresent }).Count -gt 1) { throw 'Choose one measurement suite' }
if (!$IsWindows -or [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'X64') { throw 'Windows x64 required' }
if (Test-Path -LiteralPath $Output) { throw 'Choose a new directory' }
if ($env:VK_INSTANCE_LAYERS -or $env:VK_LOADER_LAYERS_ENABLE) { throw 'Remove forced Vulkan layers for timing' }
$root = (New-Item -ItemType Directory -Path $Output).FullName
# A corrected verifier can run against the original clean checkout. Build
# the probe and its control shaders together from that same revision.
& "$ProbeRoot/Build-Probe.ps1" -Root $root -SdkBin $SdkBin
$probe = "$ProbeRoot/bin/Release/net11.0/Kne.GraphicsPrototype.WindowProbe.dll"
# Separate processes make a native crash, timeout or wrong route a failure.
# Only code 2 with matching attempt history is an expected rejection.
function Test-Case([string]$mode,[string]$scenario,[string]$order,[int]$expected = 0) {
    $id = "$mode-$scenario$suffix"
    $long = $scenario -in 'paired','restart','surfaces','devices','exact','bounded','fresh','reopen'
    $measured = $long -or $scenario -eq 'stress'
    $limit = if ($long) { 300000 } else { 90000 }
    $info = [Diagnostics.ProcessStartInfo]::new((Get-Command dotnet).Source)
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    foreach ($arg in $probe,'recover',$mode,$root,"$root/$id",$scenario) { $info.ArgumentList.Add($arg) }
    if ($Clients -and $mode -eq 'vk' -and $suffix) { $info.ArgumentList.Add([string]$adapter) }
    $info.Environment['VK_LAYER_PATH'] = (Resolve-Path $SdkBin).Path
    $info.Environment['VK_LAYER_VALIDATE_SYNC'] = '1'
    $info.Environment['VK_LAYER_DEBUG_ACTION'] = 'VK_DBG_LAYER_ACTION_LOG_MSG'
    $info.Environment['VK_LAYER_LOG_FILENAME'] = 'stdout'
    $info.Environment['VK_LAYER_REPORT_FLAGS'] = 'warn,error,perf,info'
    $process = [Diagnostics.Process]::Start($info)
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        if (!$process.WaitForExit($limit)) { $process.Kill($true); $process.WaitForExit(); throw "$id timeout" }
        $log = $stdout.GetAwaiter().GetResult() + $stderr.GetAwaiter().GetResult()
        $log.TrimEnd() | Set-Content "$root/$id.txt"
        $code = $process.ExitCode
        if ($code -ne $expected -or $log -match 'Validation (Error|Warning|Performance)|VUID-|SYNC-HAZARD') {
            throw "$id failed with $code, see $id.txt"
        }
    } finally {
        # ReadToEndAsync leaves the two redirected readers owned by the caller.
        # Release their pipe handles before measuring the supervising process.
        $process.StandardOutput.Dispose()
        $process.StandardError.Dispose()
        $process.Dispose()
    }

    $report = Get-Content "$root/$id/report.json" -Raw | ConvertFrom-Json
    foreach ($life in $report.Lifetimes) {
        $keys = @($life.Created.psobject.Properties.Name) + @($life.Released.psobject.Properties.Name)
        foreach ($key in $keys | Where-Object { $_ } | Sort-Object -Unique) {
            if ([int]$life.Created.$key -ne [int]$life.Released.$key) { throw "$id leaked $key on $($life.Api)" }
        }
        if (!$life.LastStep -or (($life.Created.device -or $life.Created.texture) -and !$life.Adapter)) {
            throw "$id incomplete lifetime"
        }
    }
    if ($report.Lifetimes.Count -ne $order.Length) { throw "$id missing device history" }
    if ($scenario.StartsWith('start-') -and $scenario.Substring(6) -notin $report.Lifetimes.Failures.Stage) {
        throw "$id missing actual failure stage"
    }
    if ($scenario -eq 'normal' -and !$log.Contains('movement=60 exact')) { throw "$id missing movement check" }
    $actual = ($report.attempts | Where-Object Stage -eq 'begin' | ForEach-Object { $_.Api.Substring(0,1) }) -join ''
    $selected = ($report.results | Select-Object -Last 1).Api
    if ($scenario -eq 'surface-switch' -and
        (($report.attempts.Stage -join ',') -cne 'begin,ready,acquire,rebuild-Surface,rebuild,begin,ready' -or
         $report.attempts[4].Error -cne 'injected')) {
        throw "$id expected surface loss followed by device failure during rebuild"
    }
    $sessions = if ($long) { 90 } elseif ($scenario -eq 'stress') { 30 } elseif ($scenario -eq 'cycles') { 10 } elseif ($scenario -in 'reopen-checked','reopen-loss') { 3 } elseif ($expected -and ($scenario.StartsWith('start-') -or $scenario -eq 'both')) { 0 } else { 1 }
    if ($order -ne $actual -or !$report.Balanced -or $report.faults -ne 0 -or
        $report.sessions -ne $sessions -or $report.reads -ne 2*$sessions -or
        (!$expected -and ($report.cycles -ne $sessions -or $selected.Substring(0,1) -ne $order.Substring($order.Length-1)))) {
        throw "$id unexpected route, deliveries or resources"
    }
    if (!$measured -and $report.Created.device -and $log -notmatch 'Synchronization') { throw "$id missing validation" }
    if ($measured -and $log -match 'CURRENT-VALIDATION') { throw "$id unexpected validation" }
    if ($scenario -eq 'resize' -and ($report.Created.device -gt 1 -or $report.Created.context -gt 1 -or
        $log -notmatch 'minimized=True submitted=0')) { throw "$id resize" }
    if ($scenario -eq 'cycles' -and @($log.Split("`n") | Where-Object { $_ -match '^cycles=(1|5|10) balanced=True' }).Count -ne 3) {
        throw "$id incomplete cycle series"
    }
    if ($long) {
        $devices = [int]$report.Created.device + [int]$report.Created.context
        if ($scenario -eq 'paired' -and $report.Created.window -ne 2) { throw "$id missing second window" }
        $expectedDevices = if ($scenario -eq 'reopen') { 1 } else { $order.Length }
        if ($devices -ne $expectedDevices -or $log -notmatch 'cycles=90 balanced=True' -or
            ($scenario -in 'surfaces','exact' -and @($report.attempts | Where-Object Stage -eq 'rebuild-Outdated').Count -ne 180)) {
            throw "$id unexpected device lifetime"
        }
    }
    if ($scenario -eq 'exact' -and $report.Created.chain -ne 181) { throw "$id exact-size control" }
    Write-Host "$id passed"
    [pscustomobject]@{test=$id;code=$code;attempts=$actual;selected=$selected;sessions=$report.sessions;reads=$report.reads;balanced=$report.Balanced;chains=$report.Created.chain}
}

$suffix = ''
$results = & {
    if ($Reopen) {
        Test-Case vk reopen-checked VVV
        Test-Case vk reopen-loss VVVV
        Test-Case vk fresh ('V'*90)
        Test-Case vk reopen ('V'*90)
        return
    }
    if ($Clients) {
        # Pin the physical device only for diagnostics. Keep automatic
        # selection and the GL driver's adapter policy in the other runs.
        foreach ($adapter in $Adapters) {
            $suffix = "-adapter-$adapter"
            Test-Case vk restart V
            Test-Case vk surfaces V
            Test-Case vk paired VV
            Test-Case vk stress ('V'*60)
            foreach ($variant in 'bare','swap') {
                dotnet $probe devices $adapter $variant *> "$root/device-$adapter-$variant.log"
                if ($LASTEXITCODE) { throw "Device series $adapter/$variant" }
            }
        }
        $suffix = ''
        Test-Case gl restart O
        Test-Case gl surfaces O
        Test-Case gl paired OO
        Test-Case gl stress ('O'*60)
        Test-Case vk exact V
        return
    }
    if ($Isolated) {
        # The 5.8 transport starts a separate graphics client for each run.
        # Measure the supervisor only after the pipes and process are closed.
        $owner = [Diagnostics.Process]::GetCurrentProcess()
        try {
            foreach ($cycle in 1..90) {
                $suffix = "-$cycle"
                $test = Test-Case vk loss-device-lost VV
                $owner.Refresh()
                [pscustomobject]@{
                    test=$test.test;attempts=$test.attempts;reads=$test.reads;balanced=$test.balanced
                    handles=$owner.HandleCount;private=$owner.PrivateMemorySize64;ws=$owner.WorkingSet64
                }
            }
        } finally { $owner.Dispose() }
        return
    }
    if ($ResizePairs) {
        # Run both orders in fresh processes. A device without maintenance1
        # can still render correctly. Report the actual number of chains.
        foreach ($round in 1..4) {
            $suffix = "-$round"
            $series = if ($round % 2) { 'exact','surfaces' } else { 'surfaces','exact' }
            foreach ($variant in $series) { Test-Case vk $variant V }
            foreach ($image in 'alternate','restored') {
                $reference = (Get-FileHash "$root/vk-exact$suffix/$image.png").Hash
                if ((Get-FileHash "$root/vk-surfaces$suffix/$image.png").Hash -ne $reference) {
                    throw "Mismatched $image capture, pair $round"
                }
            }
        }
        return
    }
    if ($Memory) {
        foreach ($api in 'vk','gl') {
            $one = if ($api -eq 'vk') { 'V' } else { 'O' }
            Test-Case $api restart $one
            Test-Case $api surfaces $one
            Test-Case $api devices ($one*180)
        }
        return
    }
    Test-Case auto normal V
    Test-Case auto both VO 2
    foreach ($step in 'loader','window','instance','surface','adapter','queue','device','format','swapchain','assets','targets','text','control','acquire','submitted','present','ready') {
        Test-Case auto "start-$step" VO
    }
    foreach ($api in 'vk','gl') {
        $one = if ($api -eq 'vk') { 'V' } else { 'O' }
        Test-Case $api normal $one
        Test-Case $api start-text $one 2
        $failed = if ($api -eq 'vk') { 'VVVV' } else { 'OO' }
        Test-Case $api exhaust $failed 2
        Test-Case $api resize $one
        Test-Case $api windows ($one*2)
        Test-Case $api cycles ($one*20)
        Test-Case $api stress ($one*60)
    }
    foreach ($step in 'loader','window','context','format','assets','targets','control','submitted','present','ready') {
        Test-Case gl "start-$step" O 2
    }
    foreach ($step in 'acquire','present') {
        foreach ($cause in 'outdated','suboptimal','surface') { Test-Case vk "loss-$step-$cause" V }
    }
    Test-Case vk loss-device-lost VV
    Test-Case gl loss-context-lost OO
    Test-Case auto bounded VVVVO
    Test-Case auto resize-switch VVVVO
    Test-Case auto switch VVVVO
    # FaultPlan.OnStep throws OutputFault (Device) during the surface
    # rebuild. The first replacement succeeds. The switch and exhaust
    # cases above and below consume all three attempts before using GL.
    Test-Case auto surface-switch VV
    Test-Case auto exhaust VVVVO 2
}
$results | Export-Csv "$root/summary.csv"
"Checked $($results.Count) cases"

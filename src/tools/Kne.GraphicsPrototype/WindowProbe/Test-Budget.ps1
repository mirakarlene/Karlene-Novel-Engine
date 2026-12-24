# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# PowerShell 7 x64, one unlocked desktop. Run each series in a separate
# process. An interrupted round leaves its input and raw traces intact.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output,
    [ValidateSet('aa','forward','reverse','replay','control','long','stamp')][string]$Series,
    [switch]$EveryUpdate, [switch]$Lidara, [string]$Wpf, [string]$SdkBin="$env:VULKAN_SDK/Bin",
    [ValidateRange(1,5)][int]$Rounds=5,
    [ValidateRange(1,5)][int]$FirstRound=1)
if ($FirstRound -gt $Rounds) { throw 'Empty range' }
$ErrorActionPreference='Stop'
if ($Lidara -and $Series -eq 'control') { throw 'Tracking control has no dialogue' }
$env:KNE_BUDGET_UI = if ($Lidara) { 'lidara' } else { 'legacy' }
if (!$IsWindows -or !$Series -or (Test-Path -LiteralPath $Output)) { throw 'Choose a series and new output directory' }
if ($env:VK_INSTANCE_LAYERS -or $env:VK_LOADER_LAYERS_ENABLE -or $env:DOTNET_STARTUP_HOOKS) { throw 'Remove forced hooks' }
if (Get-Process KNE -ErrorAction SilentlyContinue) { throw 'Close KNE before sampling' }
$dir=(New-Item -ItemType Directory -Path $Output).FullName
$src=(Resolve-Path "$PSScriptRoot/../../..").Path
$probe="$PSScriptRoot/bin/Release/net11.0/Kne.GraphicsPrototype.WindowProbe.dll"
$refs=(Resolve-Path "$src/../docs/architecture/phase-6/references/1280").Path
$observer=(Resolve-Path "$src/tools/Kne.Baseline/bin/Release/net11.0-windows/Observe.exe").Path
$timed=$Series -in 'aa','forward','reverse','stamp'
if ($Series -eq 'stamp') {
    $env:KNE_BUDGET_STAMP='1'
    $EveryUpdate=$true
} else { Remove-Item Env:KNE_BUDGET_STAMP -ErrorAction SilentlyContinue }
if ($EveryUpdate -and !$timed -and $Series -ne 'control') { throw 'No observer for this series' }
if ($EveryUpdate) { $env:KNE_WGC_ALL='1' }
else { Remove-Item Env:KNE_WGC_ALL -ErrorAction SilentlyContinue }
if ($timed -and $Series -ne 'stamp') {
    $Wpf=(Resolve-Path $Wpf).Path
    if ((Get-Content "$Wpf/mode.txt") -ne 'timing') { throw 'Full/Run.ps1 -Mode timing -BuildOnly required' }
    $env:KNE_FULL_INPUT="$Wpf/input"
    if ($EveryUpdate) {
        # Use the same observer binary for WPF and both APIs. Leave the
        # historical timing tree unchanged for earlier protocol repeats.
        Copy-Item "$Wpf/input" "$dir/input" -Recurse
        Copy-Item $observer "$dir/input/Observe.exe" -Force
        $env:KNE_FULL_INPUT="$dir/input"
    }
    $env:KNE_FULL_WIDTH='1280'
}
if ($timed) {
    $env:KNE_GPU_TEST='1'
    $env:KNE_TEST_PROFILE='GPU'
    $env:KNE_BUDGET_OBSERVER=$observer
} else { Remove-Item Env:KNE_BUDGET_OBSERVER -ErrorAction SilentlyContinue }
$env:KNE_BUDGET_SECONDS=if ($Series -eq 'long') { '90' } else { '10' }
& "$PSScriptRoot/Build-Probe.ps1" -Root $dir -SdkBin $SdkBin -BaseOnly
dotnet build "$src/KNE.Tests/KNE.Tests.csproj" -c Release
if ($LASTEXITCODE) { throw 'Host build failed' }

function Invoke-TestHost($project,$case,$id,$file) {
    dotnet test $project -c Release --no-build --filter "FullyQualifiedName=$case" --results-directory $dir --logger "trx;LogFileName=$id.trx" *> "$dir/$id.log"
    if ($LASTEXITCODE) { throw "See $id.log" }
    [xml]$result=Get-Content "$dir/$id.trx" -Raw
    if ($result.TestRun.ResultSummary.Counters.passed -ne 1 -or !(Test-Path -LiteralPath $file)) { throw "Incomplete $id" }
}

# AA repeats the same configuration. The other series reverse the whole
# order to change the sign of each pairwise order effect.
foreach ($round in $FirstRound..$Rounds) {
    $order=if ($Series -eq 'stamp') { 'gl','reserve','vk' } elseif ($timed) { 'wpf','vk','gl','reserve' } elseif ($Series -eq 'control') { 'vk','gl' } else { 'vk','gl','reserve' }
    if ($Series -ne 'aa' -and (($round % 2 -eq 0) -xor ($Series -eq 'reverse'))) { [array]::Reverse($order) }
    $root=(New-Item -ItemType Directory "$dir/$round").FullName
    Copy-Item "$dir/*.spv" $root
    foreach ($api in $order) {
        $id="$round-$api"
        $target="$root/$api"
        "$round $api" | Add-Content "$dir/order.txt"
        if ($api -eq 'wpf') {
            $env:KNE_FULL_OUTPUT=(New-Item -ItemType Directory $target).FullName
            Invoke-TestHost "$Wpf/tree/src/KNE.Tests/KNE.Tests.csproj" KNE.Tests.Phase6.FullCapture.Capture $id "$target/motion.json"
        } elseif ($timed) {
            $env:KNE_BUDGET=$root
            $env:KNE_BUDGET_API=$api
            Invoke-TestHost "$src/KNE.Tests/KNE.Tests.csproj" KNE.Tests.Phase6.LiveGraphicsTests.MeasurePlayer $id "$target/roles.json"
        } elseif ($Series -eq 'control') {
            dotnet $probe track $api $root $target $observer *> "$dir/$id.log"
            if ($LASTEXITCODE -or !(Test-Path "$target/positions.csv")) { throw "Control $id" }
        } else {
            dotnet $probe replay-budget $api $root $target $refs *> "$dir/$id.log"
            if ($LASTEXITCODE) { throw "Replay $id" }
        }
        if ($api -ne 'wpf' -and $Series -ne 'control') {
            $data=Get-Content "$target/budget.json" -Raw | ConvertFrom-Json
            if (!$data.Balanced -or $data.commands.Count -ne 10 -or $data.live -ne $timed -or
                $data.lidara -ne $Lidara.IsPresent) { throw "Unexpected run $id" }
            if ($timed) {
                $points=Import-Csv "$target/display.csv"
                $before=$points | Where-Object { [long]$_.time100ns -lt $data.trigger } | Select-Object -Last 1
                $after=$points | Where-Object { [long]$_.time100ns -ge $data.published -and [long]$_.time100ns -lt $data.start -and $_.hash -ne $before.hash }
                $moving=@($points | Where-Object { [long]$_.time100ns -ge $data.start -and [long]$_.time100ns -lt $data.end })
                if (!$before -or !$after -or $moving.Count -lt 2 -or [long]$moving[0].time100ns-$data.start -gt 5000000 -or
                    $data.end-[long]$moving[-1].time100ns -gt 5000000) { throw "Incomplete capture $id" }
            }
        }
        if ($EveryUpdate -and !(Test-Path "$target/interval.txt")) { throw "Missing WGC interval confirmation $id" }
        if ($Series -eq 'stamp') {
            if (!$data.phases -or !$moving[0].frame) { throw "No frame id for $id" }
            & "$PSScriptRoot/Measure-Stamp.ps1" -Folder $target
        }
        Write-Output "$Series $id passed"
    }
}

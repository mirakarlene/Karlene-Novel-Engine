# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Same binary, session recording, window and clock. Keep each pair adjacent
# and reverse the entire schedule, including the order inside each pair.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output, [switch]$Reverse,
    [string]$SdkBin="$env:VULKAN_SDK/Bin")
$ErrorActionPreference='Stop'
if (!$IsWindows -or (Test-Path $Output) -or (Get-Process KNE -ErrorAction SilentlyContinue) -or
    $env:VK_INSTANCE_LAYERS -or $env:VK_LOADER_LAYERS_ENABLE -or $env:DOTNET_STARTUP_HOOKS) {
    throw 'Use an idle Windows desktop and a fresh output directory'
}
$dir=(New-Item -ItemType Directory $Output).FullName
$probe="$PSScriptRoot/bin/Release/net11.0/Kne.GraphicsPrototype.WindowProbe.dll"
$refs=(Resolve-Path "$PSScriptRoot/../../../../docs/architecture/phase-6/references/1280").Path
& "$PSScriptRoot/Build-Probe.ps1" -Root $dir -SdkBin $SdkBin -BaseOnly
$env:KNE_BUDGET_SECONDS='10'
Remove-Item Env:KNE_BUDGET_OBSERVER,Env:KNE_BUDGET_STAMP -ErrorAction SilentlyContinue
foreach ($i in 1..5) {
    $apis='vk','gl','reserve'
    $arms='legacy','lidara'
    if (($i%2 -eq 0) -xor $Reverse.IsPresent) {
        [array]::Reverse($apis)
        [array]::Reverse($arms)
    }
    foreach ($api in $apis) {
        $events=$null
        foreach ($arm in $arms) {
            $env:KNE_BUDGET_UI=$arm
            $path="$dir/$arm/$i/$api"
            "$i $api $arm" | Add-Content "$dir/order.txt"
            dotnet $probe replay-budget $api $dir $path $refs *> "$dir/$i-$api-$arm.log"
            if ($LASTEXITCODE) { throw "Replay $i $api $arm" }
            $data=Get-Content "$path/budget.json" -Raw | ConvertFrom-Json
            $current=$data.commands.events -join '|'
            if (!$data.Balanced -or $data.live -or $data.seconds -ne 10 -or
                $data.lidara -ne ($arm -eq 'lidara') -or $data.commands.Count -ne 10 -or
                ($null -ne $events -and $events -ne $current)) { throw "Invalid pair $i $api $arm" }
            $events=$current
            "$i $api" | Add-Content "$dir/$arm/order.txt"
        }
    }
}
foreach ($arm in 'legacy','lidara') {
    & "$PSScriptRoot/Measure-Budget.ps1" -Source "$dir/$arm" -Output "$dir/report/$arm"
}

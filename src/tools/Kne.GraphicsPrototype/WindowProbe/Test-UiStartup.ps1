# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Short replays for attributing cold startup. Do not mix with the ten-second
# motion budget. The main thread includes both command generation and paint.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output, [switch]$ComparePreparation, [string]$SdkBin="$env:VULKAN_SDK/Bin")
$ErrorActionPreference='Stop'
[Threading.Thread]::CurrentThread.CurrentCulture=[cultureinfo]::InvariantCulture
if (!$IsWindows -or (Test-Path $Output) -or (Get-Process KNE -ErrorAction SilentlyContinue) -or
    $env:VK_INSTANCE_LAYERS -or $env:VK_LOADER_LAYERS_ENABLE -or $env:DOTNET_STARTUP_HOOKS) {
    throw 'Use an idle Windows desktop and a fresh output directory'
}
$dir=(New-Item -ItemType Directory $Output).FullName
$probe="$PSScriptRoot/bin/Release/net11.0/Kne.GraphicsPrototype.WindowProbe.dll"
$refs=(Resolve-Path "$PSScriptRoot/../../../../docs/architecture/phase-6/references/1280").Path
& "$PSScriptRoot/Build-Probe.ps1" -Root $dir -SdkBin $SdkBin -BaseOnly
$env:KNE_BUDGET_SECONDS='1'
$env:KNE_BUDGET_JIT='1'
Remove-Item Env:KNE_BUDGET_OBSERVER,Env:KNE_BUDGET_STAMP -ErrorAction SilentlyContinue
$rows=foreach ($i in 1..5) {
    $arms=if ($ComparePreparation) { 'cold','lidara' } else { 'legacy','lidara' }
    if ($i%2 -eq 0) { [array]::Reverse($arms) }
    foreach ($api in 'vk','gl') {
        foreach ($arm in $arms) {
            $env:KNE_BUDGET_UI=if ($arm -eq 'legacy') { 'legacy' } else { 'lidara' }
            $env:KNE_BUDGET_COLD=if ($arm -eq 'cold') { '1' } else { '0' }
            $id="$i-$api-$arm"
            dotnet $probe replay-budget $api $dir "$dir/$id" $refs *> "$dir/$id.log"
            if ($LASTEXITCODE) { throw "Replay $id" }
            $data=Get-Content "$dir/$id/budget.json" -Raw | ConvertFrom-Json
            if (!$data.Balanced -or $data.live -or $data.mode -ne $api -or $data.commands.Count -ne 10 -or
                $data.lidara -ne ($arm -ne 'legacy') -or $data.warm -ne ($arm -eq 'lidara') -or $data.commands[0].methods -le 0 -or
                $data.commands[0].jitMs -le 0) { throw "Missing data $id" }
            foreach ($c in $data.commands) {
                [pscustomobject]@{round=$i;api=$api;arm=$arm;step=$c.version
                    openMs=$data.open/10000;sinceStartMs=$c.sinceStart/10000
                    created=$c.ui.Created;reused=$c.ui.Reused;detached=$c.ui.Detached;measured=$c.layout.Measured
                    submitMs=$c.submit/10000;paintMs=$c.paint/10000;jitMs=$c.jitMs;methods=$c.methods}
            }
        }
    }
}
$rows | Export-Csv "$dir/startup.csv"

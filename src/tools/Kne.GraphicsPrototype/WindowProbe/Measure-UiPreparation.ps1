# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Reduce Test-UiStartup -ComparePreparation without mixing its measurements
# with the legacy-vs-Lidara series. All numbers are from the same executable.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Source, [Parameter(Mandatory)][string]$Output)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
[Threading.Thread]::CurrentThread.CurrentCulture=[cultureinfo]::InvariantCulture
$rows=Import-Csv "$Source/startup.csv"
if ($rows.Count -ne 200) { throw 'Expected ten pairs of ten publications' }
$index=0
$starts=foreach ($round in 1..5) {
    $arms='cold','lidara'
    if ($round % 2 -eq 0) { [array]::Reverse($arms) }
    foreach ($api in 'vk','gl') {
        $events=$null
        foreach ($arm in $arms) {
            $id="$round-$api-$arm"
            $d=Get-Content "$Source/$id/budget.json" -Raw | ConvertFrom-Json
            $first=$rows[$index]
            if (!$d.Balanced -or !$d.lidara -or $d.live -or $d.mode -ne $api -or $d.seconds -ne 1 -or
                $d.warm -ne ($arm -eq 'lidara') -or $d.commands.Count -ne 10) { throw "Invalid pair $id" }
            $current=$d.commands.events -join '|'
            if ($null -ne $events -and $current -ne $events) { throw "Different commands $id" }
            $events=$current
            foreach ($c in $d.commands) {
                $row=$rows[$index++]
                if ($row.round -ne "$round" -or $row.api -ne $api -or $row.arm -ne $arm -or
                    $row.step -ne "$($c.version)" -or [double]$row.sinceStartMs -ne $c.sinceStart/10000 -or
                    [double]$row.paintMs -ne $c.paint/10000 -or [double]$row.jitMs -ne $c.jitMs) { throw "Unexpected row $id" }
            }
            $last=$d.commands[-1]
            if (!$last.ui.Reused -or !$last.ui.Detached) { throw "Missing reconciliation or restart $id" }
            $m=Get-Content "$Source/$id/step1.json" -Raw | ConvertFrom-Json
            [pscustomobject]@{round=$round;api=$api;arm=$arm;sinceStartMs=[double]$first.sinceStartMs
                openMs=[double]$first.openMs;paintMs=[double]$first.paintMs;jitMs=[double]$first.jitMs
                wsMiB=$m.ws/1MB;privateMiB=$m.priv/1MB;dedicatedMiB=$m.dedicated/1MB;allocatedMiB=$m.allocated/1MB
                created=$last.ui.Created;reused=$last.ui.Reused;detached=$last.ui.Detached;measured=$last.layout.Measured}
        }
    }
}
$summary=foreach ($api in 'vk','gl') {
    $a=@($starts | Where-Object { $_.api -eq $api -and $_.arm -eq 'cold' })
    $b=@($starts | Where-Object { $_.api -eq $api -and $_.arm -eq 'lidara' })
    foreach ($key in 'sinceStartMs','openMs','paintMs','jitMs','wsMiB','privateMiB','dedicatedMiB','allocatedMiB') {
        $delta=foreach ($i in 0..4) { $b[$i].$key - $a[$i].$key }
        [pscustomobject]@{api=$api;metric=$key;cold=($a.$key | Sort-Object)[2];prepared=($b.$key | Sort-Object)[2]
            pairedMedian=($delta | Sort-Object)[2];differences=$delta -join ' '}
    }
}
$out=(New-Item -ItemType Directory $Output).FullName
$starts | Export-Csv "$out/starts.csv"
$summary | Export-Csv "$out/pairs.csv"
$rows | Export-Csv "$out/steps.csv"

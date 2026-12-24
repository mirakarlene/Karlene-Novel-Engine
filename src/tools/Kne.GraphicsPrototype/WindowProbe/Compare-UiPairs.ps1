# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Reduce the replay pairs separately from live WGC measurements. A round
# must contain both arms on each API in the original order, even after retry.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Forward,[Parameter(Mandatory)][string]$Reverse,
      [Parameter(Mandatory)][string]$Output)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
[Threading.Thread]::CurrentThread.CurrentCulture=[cultureinfo]::InvariantCulture
$target=(New-Item -ItemType Directory $Output).FullName
$measurements=@{}
$tree=foreach ($series in 'forward','reverse') {
    $root=if ($series -eq 'forward') { $Forward } else { $Reverse }
    $order=Get-Content "$root/order.txt"
    $expected=foreach ($round in 1..5) {
        $routes='vk','gl','reserve'
        $arms='legacy','lidara'
        if (($round%2 -eq 0) -xor ($series -eq 'reverse')) {
            [array]::Reverse($routes)
            [array]::Reverse($arms)
        }
        foreach ($route in $routes) { foreach ($arm in $arms) { "$round $route $arm" } }
    }
    if (($order -join '|') -ne ($expected -join '|')) { throw "Invalid pair schedule $series" }
    foreach ($arm in 'legacy','lidara') {
        $rows=Import-Csv "$root/report/$arm/runs.csv"
        $ids=@($expected | Where-Object { $_.EndsWith($arm) } | ForEach-Object { $_.Split(' ')[0,1] -join '-' })
        if (($rows.id -join '|') -ne ($ids -join '|')) { throw "Invalid report $series $arm" }
        foreach ($row in $rows) {
            $id=$row.id
            $round,$api=$id.Split('-')
            $d=Get-Content "$root/$arm/$round/$api/budget.json" -Raw | ConvertFrom-Json
            if ($d.live -or !$d.Balanced -or $d.lidara -ne ($arm -eq 'lidara') -or
                $d.mode -ne $api -or $d.commands.Count -ne 10 -or $d.seconds -ne 10 -or
                $d.motionHits -ne @($d.raw | Where-Object Phase -eq 'motion').Count) { throw "Bad $series/$arm/$id" }
            $measurements["$series-$arm-$id"]=$row
            if ($arm -eq 'legacy') { continue }
            foreach ($c in $d.commands) {
                [pscustomobject]@{
                    series=$series;id=$id;step=$c.version
                    created=$c.ui.Created;reused=$c.ui.Reused;updated=$c.ui.Updated;detached=$c.ui.Detached
                    measured=$c.layout.Measured;arranged=$c.layout.Arranged;lines=$c.layout.Lines;commands=$c.layout.Commands
                }
            }
        }
    }
}
$tree | Export-Csv "$target/tree.csv"
function Get-Median($v) { ($v | Sort-Object)[2] }
$table=foreach ($series in 'forward','reverse') {
    foreach ($api in 'vk','gl','reserve') {
        foreach ($metric in 'dialogueMs','publishMs','send50','send95','send99','sendMax','gpu95','record95','cpuMs','allocMiB','wsMiB','privateMiB','dedicatedMiB','sharedMiB') {
            $a=@()
            $b=@()
            $delta=foreach ($i in 1..5) {
                $values=foreach ($arm in 'legacy','lidara') {
                    $raw=$measurements["$series-$arm-$i-$api"].$metric
                    if ([string]::IsNullOrWhiteSpace($raw)) { throw "Missing $metric $series-$arm-$i-$api" }
                    [double]$raw
                }
                $a+=$values[0]
                $b+=$values[1]
                $values[1]-$values[0]
            }
            [pscustomobject]@{
                series=$series;api=$api;metric=$metric;legacy=Get-Median $a;lidara=Get-Median $b
                delta=Get-Median $delta;higher=@($delta | Where-Object { $_ -gt 0 }).Count
                differences=$delta -join ' '
            }
        }
    }
}
$table | Export-Csv "$target/ui-pairs.csv"

# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Root,
    [ValidateRange(1,10)][int] $Pairs = 10
)
$ErrorActionPreference = 'Stop'
$Root = (Resolve-Path -LiteralPath $Root).Path

function Get-Quantile($Group, $Field, [switch] $P95) {
    $values = @($Group | ForEach-Object {
        if ($null -ne $_.$Field -and $_.$Field -ne '') {
            $value = [double]::Parse($_.$Field, [cultureinfo]::InvariantCulture)
            if (![double]::IsFinite($value) -or $value -lt 0) { throw "Invalid $Field" }
            $value
        }
    } | Sort-Object)
    $n = $values.Count
    if (!$n) { return '' }
    if ($n -ne $Group.Count) { throw "Incomplete $Field" }
    if ($P95) { return $values[[math]::Ceiling($n * .95) - 1] }
    return ($values[($n - 1) -shr 1] + $values[$n -shr 1]) / 2
}

function Get-Route($Rows, $Label, $Commands, $Count) {
    $groups = @($Rows | Group-Object command)
    if ($groups.Count -ne $Commands) { throw "Incomplete $Label route in $path" }
    foreach ($g in $groups) {
        if ($g.Count -ne $Count) { throw "Incomplete $($g.Name) in $path" }
        $columns = @($pair, $arm, $Label, $g.Name,
            (Get-Quantile $g.Group client_ms), (Get-Quantile $g.Group client_ms -P95))
        foreach ($field in 'logic_ms', 'sent', 'received', 'worker_ws', 'worker_private', 'allocated') {
            $columns += Get-Quantile $g.Group $field
        }
        (($columns + $Count) -join "`t").Replace(',', '.')
    }
}

$raw = [Collections.Generic.List[string]]::new()
$routes = @("pair`tarm`troute`tcommand`tmedian_ms`tp95_ms`tlogic_ms`tsent`treceived`tworker_ws`tworker_private`tallocated`tn")
$retained = @("pair`tarm`tcycle`talive`tmanaged`tws`tprivate`thandles")
foreach ($pair in 1..$Pairs) {
    foreach ($arm in 'A', 'B') {
        $path = "$Root/$pair-$arm.tsv"
        foreach ($suffix in '', '.client', '.life', '.history', '.opening', '.stages', '.retained', '.recovery') {
            $raw.Add("$path$suffix")
        }
        $wire = Import-Csv $path -Delimiter "`t"
        $history = Import-Csv "$path.history" -Delimiter "`t"
        if ($history.Count -ne 398 -or ($wire + $history).Where({ $_.pair -ne $pair -or $_.arm -ne $arm }).Count) {
            throw "Mismatched route in $path"
        }
        $routes += Get-Route $wire wire 11 30
        $routes += Get-Route $history.Where({ [int]$_.line -gt 180 }) history 2 20
        $routes += Get-Route (Import-Csv "$path.opening" -Delimiter "`t") opening 4 20
        # The last column on worker.serialize covers the entire capture cycle.
        $stages = Import-Csv "$path.stages" -Delimiter "`t" -Header id,command,client_ms,allocated
        foreach ($id in 252..451) {
            $i = ($id - 252) * 2
            if ($stages[$i].id -ne $id -or $stages[$i+1].id -ne $id -or
                $stages[$i].command -ne 'worker.checkpoint' -or $stages[$i+1].command -ne 'worker.serialize') {
                throw "Unexpected stage order at $id in $path"
            }
            $stages[$i].allocated = ''
        }
        $routes += Get-Route $stages capture 2 200
        $recovery = Import-Csv "$path.recovery" -Delimiter "`t"
        $ms = Get-Quantile @($recovery) recovery_ms
        if ($null -eq $ms -or $ms -le 0) { throw "Missing recovery in $path" }
        $routes += "$pair`t$arm`trecovery`ttick`t$ms`t`t`t`t`t`t`t`t1"
        $cycles = Get-Content "$path.retained" | Select-Object -Skip 1
        if (($cycles.ForEach({ $_.Split("`t")[0] }) -join ',') -ne '1,5,10') { throw "Missing cycles in $path" }
        $retained += $cycles.ForEach({ "$pair`t$arm`t$_" })
    }
}
[IO.File]::WriteAllLines("$Root/routes.tsv", [string[]]$routes)
[IO.File]::WriteAllLines("$Root/retained.tsv", [string[]]$retained)
Compress-Archive -LiteralPath $raw.ToArray() -DestinationPath "$Root/samples.zip"

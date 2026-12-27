# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.0
param([Parameter(Mandatory)][string]$Root, [switch]$Background, [switch]$Sync)

$ErrorActionPreference = 'Stop'
function Get-Percentile([double[]]$Values, [int]$Percent) {
    $sorted = @($Values | Sort-Object)
    return $sorted[[math]::Ceiling($sorted.Count*$Percent/100)-1]
}

# Refuse partial or appended runs. A flush-only run has no evidence of
# visibility and is never labelled as a measurement of a screen change.
$rows = foreach ($width in 640,1280) {
    $lines = Get-Content -LiteralPath "$Root/screen$width/embedding.txt"
    if (@($lines -like "window=${width}x*").Count -ne 1) { throw "Window $width" }
    $modes = if ($Background) { 'flush' } elseif ($Sync) { 'flush','pixel' } else { 'flush','direct' }
    $routes = if ($Sync) { 'wpf','full','region','pulse' } else { 'wpf','full','region','all','latest' }
    if (@($lines -like '* route=*').Count -ne 2 * $routes.Count * @($modes).Count * 40) {
        throw "Unexpected number of samples for $width"
    }
    foreach ($api in 'Vulkan','OpenGL') {
        $key = "$width-$api"
        $checks = if ($Background) { 'gpu' } else { 'gpu','viewport' }
        foreach ($check in $checks) {
            $line = @($lines -match "^$key-$check pixels=\d+x\d+ changed=\d+ outside1=0 max=[01]$")
            if ($line.Count -ne 1) { throw "$key $check" }
        }
        foreach ($mode in $modes) {
            foreach ($route in $routes) {
                $values = @($lines -like "$key route=$route mode=$mode *" | ForEach-Object {
                    $row = @{}
                    foreach ($field in ($_ -split ' ' | Select-Object -Skip 3)) {
                        $name,$value = $field.Split('=')
                        $row[$name] = [double]::Parse($value, [cultureinfo]::InvariantCulture)
                    }
                    foreach ($name in 'pair','sample','submit','dispatch','first','end','polls','ticks') {
                        if (!$row.ContainsKey($name) -or ![double]::IsFinite($row[$name]) -or $row[$name] -lt 0) {
                            throw "$key $mode $route $name"
                        }
                    }
                    if ($row.submit -gt $row.dispatch -or $row.dispatch -gt $row.first -or $row.first -gt $row.end) {
                        throw "$key $mode $route timestamps"
                    }
                    [pscustomobject]$row
                })
                if ($values.Count -ne 40) { throw "$key $mode $route count" }
                foreach ($pair in 0..4) {
                    $series = @($values | Where-Object pair -eq $pair | Sort-Object sample)
                    if (($series.sample -join ',') -ne '0,1,2,3,4,5,6,7') { throw "$key $mode $route $pair" }
                }
                $result = [ordered]@{ width=$width; api=$api; mode=$mode; route=$route; count=$values.Count }
                foreach ($field in 'submit','dispatch','first','end','polls','ticks') {
                    foreach ($percent in 50,95) {
                        $p = Get-Percentile $values.$field $percent
                        $result["${field}P$percent"] = $p.ToString([cultureinfo]::InvariantCulture)
                    }
                }
                [pscustomobject]$result
            }
        }
    }
}
$rows | Export-Csv "$Root/timings.csv" -NoTypeInformation -UseQuotes AsNeeded
$rows | Format-Table width,api,mode,route,submitP50,submitP95,firstP50,endP50,endP95,pollsP50,ticksP50

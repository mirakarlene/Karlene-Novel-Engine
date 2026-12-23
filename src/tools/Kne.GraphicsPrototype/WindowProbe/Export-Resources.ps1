# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Export the process counters and object ledger together. Absolute paths and
# machine-specific clock origins are deliberately excluded.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Source, [Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference = 'Stop'
[Threading.Thread]::CurrentThread.CurrentCulture = [cultureinfo]::InvariantCulture
$root = (Resolve-Path $Source).Path
$rows = foreach ($round in Get-ChildItem $root -Directory | Where-Object Name -Match '^[1-5]$' | Sort-Object Name) {
    $dir = $round.FullName
    foreach ($api in 'vk', 'exact', 'gl') {
        $chains = @(Select-String -Path "$dir/$api.log" -Pattern '^swap=').Count
        $points = Get-Content "$dir/$api/resources.json" -Raw | ConvertFrom-Json
        foreach ($sample in $points) {
            $process = Get-Content "$dir/$api/$($sample.point).json" -Raw | ConvertFrom-Json
            $row = [ordered]@{ round=$round.Name; api=$api; chainsTotal=$chains }
            foreach ($value in $sample,$sample.Stats,$process) {
                foreach ($item in $value.PSObject.Properties) {
                    if ($item.Name -notin 'Stats','at') { $row[$item.Name] = $item.Value }
                }
            }
            [pscustomobject]$row
        }
    }
}
if (!$rows) { throw 'Empty resource series' }
$rows | Export-Csv -UseQuotes AsNeeded -NoClobber -Path $Destination

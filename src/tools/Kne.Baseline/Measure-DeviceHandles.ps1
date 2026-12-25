# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output, [int[]]$Adapters = @(0))
$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT') { throw 'Windows Process Snapshot API required' }
$dir = (New-Item $Output -ItemType Directory).FullName
$probe = (Resolve-Path "$PSScriptRoot/../Kne.GraphicsPrototype/WindowProbe/bin/Release/net11.0/Kne.GraphicsPrototype.WindowProbe.dll").Path
$previous = $env:KNE_DEVICE_TYPES
try {
    $env:KNE_DEVICE_TYPES = '1'
    $rows = foreach ($index in $Adapters) {
        foreach ($mode in 'bare','swap') {
            # No swapchain, instance replacement, SDL or scene. "swap" only
            # enables the extension. Always record the actual adapter name.
            $lines = @(dotnet $probe devices $index $mode)
            if ($LASTEXITCODE -or $lines.Count -ne 9) { throw "Device probe failed for $index/$mode" }
            $cycles = 1,5,10,15,20,25,30,35
            foreach ($i in 1..8) {
                $values = [ordered]@{adapter=$lines[0].Split('=')[0] -replace ' id$','';mode=$mode}
                foreach ($item in $lines[$i].Split(' ')) {
                    $k,$v = $item.Split('=')
                    $values[$k] = [long]$v
                }
                if ($values.cycle -ne $cycles[$i-1] -or !$values.Contains('event')) { throw 'Missing handle sample' }
                [pscustomobject]$values
            }
        }
    }
    $rows | Export-Csv "$dir/handles.csv" -NoTypeInformation -Encoding UTF8
} finally {
    $env:KNE_DEVICE_TYPES = $previous
}

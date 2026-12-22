# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

[CmdletBinding()]
param([Parameter(Mandatory)][string]$Source)
$ErrorActionPreference = 'Stop'
[Threading.Thread]::CurrentThread.CurrentCulture = [cultureinfo]::InvariantCulture

foreach ($id in Get-Content "$Source/order.txt") {
    $record = Get-Content "$Source/$id/cost.json" -Raw | ConvertFrom-Json
    $round,$api,$variant = $id.Split('-',3)
    $info = $record.info
    if ($record.api -ne $api -or $record.samples[-1].point -ne 'closed') { throw "Incomplete $id" }
    foreach ($row in $record.samples) {
        # Keep bytes as integers and missing PDH entries empty. The owned
        # counter covers vkAllocateMemory calls from this renderer only.
        $data = [ordered]@{
            round=$round;api=$api;variant=$variant;width=$info.Width;height=$info.Height
            format=$info.Format;images=$info.Images;samples=$info.Samples;target=$info.Intermediate
            point=$row.point;ms=[math]::Round($row.ms,4)
        }
        foreach ($name in 'ws','priv','dedicated','shared','dWs','dPriv','dVideo','dShared','owned','handles','allocated','gen0','gen1','gen2') {
            $data[$name] = $row.$name
        }
        [pscustomobject]$data
    }
}

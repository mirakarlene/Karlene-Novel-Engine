# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Isolated cost of a new window, device and one clear. Run serially,
# independently from the 1898 x 1024 live scene and the WPF workload.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output)
$ErrorActionPreference='Stop'
[Threading.Thread]::CurrentThread.CurrentCulture=[cultureinfo]::InvariantCulture
$dir=(New-Item -ItemType Directory -Path $Output).FullName
$probe="$PSScriptRoot/../Kne.GraphicsPrototype/WindowProbe"
dotnet build "$probe/Kne.GraphicsPrototype.WindowProbe.csproj" -c Release
if ($LASTEXITCODE) { throw 'Build' }
$rows=foreach ($round in 1..5) {
    $order='sdr','gl'
    if ($round % 2 -eq 0) { [array]::Reverse($order) }
    foreach ($api in $order) {
        $id="$round-$api"
        dotnet "$probe/bin/Release/net11.0/Kne.GraphicsPrototype.WindowProbe.dll" cost $api clear $dir "$dir/$id" *> "$dir/$id.log"
        if ($LASTEXITCODE) { throw $id }
        $d=Get-Content "$dir/$id/cost.json" -Raw | ConvertFrom-Json
        if ($d.variant -ne 'clear' -or $d.api -ne $api -or $d.samples[-1].point -ne 'closed' -or
            @($d.samples | Where-Object point -eq 'clear').Count -ne 1) { throw "Incomplete $id" }
        foreach ($s in $d.samples) {
            [pscustomobject]@{
                id=$id; adapter=$d.info.Adapter; width=$d.info.Width; height=$d.info.Height
                hz=$d.hz; scale=$d.scale; sync=$d.info.Sync; step=$s.point; ms=$s.ms
                ws=$s.ws; private=$s.priv; dedicated=$s.dedicated; shared=$s.shared
                allocated=$s.allocated; handles=$s.handles
            }
        }
        Write-Host "$id passed"
    }
}
$rows | Export-Csv "$dir/empty.csv"

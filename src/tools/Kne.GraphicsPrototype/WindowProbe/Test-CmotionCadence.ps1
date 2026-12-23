# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Isolate WGC cadence in the historical Cmotion route. Reuse the paired
# input and existing binaries. Do not mix these observations into the
# original WPF/Vulkan/OpenGL triples or the live player budget.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Source,[Parameter(Mandatory)][string]$Output)
$ErrorActionPreference='Stop'
[Threading.Thread]::CurrentThread.CurrentCulture=[cultureinfo]::InvariantCulture
$source=(Resolve-Path $Source).Path
$out=(New-Item -ItemType Directory -Path $Output).FullName
$probe="$PSScriptRoot/bin/Release/net11.0/Kne.GraphicsPrototype.WindowProbe.dll"
$observer="$PSScriptRoot/../../Kne.Baseline/bin/Release/net11.0-windows/Observe.exe"
$previous=$env:KNE_WGC_ALL
$raw=[Collections.Generic.List[object]]::new()
function Get-Gap95($times) {
    $values=for ($i=1;$i -lt $times.Count;$i++) {
        $gap=$times[$i]-$times[$i-1]
        if ($gap -le 0) { throw "Non-monotone observation $id" }
        $gap/10000
    }
    ($values | Sort-Object)[[math]::Ceiling($values.Count*.95)-1]
}
try {
    $results=foreach ($round in 1..5) {
        $modes='default','every'
        if ($round % 2 -eq 0) { [array]::Reverse($modes) }
        foreach ($mode in $modes) {
            $id="$round-$mode"
            $dir="$out/$id"
            if ($mode -eq 'every') { $env:KNE_WGC_ALL='1' }
            else { Remove-Item Env:KNE_WGC_ALL -ErrorAction SilentlyContinue }
            dotnet $probe motion-vk run $source $dir $observer --paired *> "$dir.txt"
            if ($LASTEXITCODE -or (Test-Path "$dir/interval.txt") -ne ($mode -eq 'every')) { throw "Capture $id" }
            foreach ($file in 'input.json','glyphs.json','skia.csv') {
                if ((Get-FileHash "$dir/$file").Hash -ne (Get-FileHash "$source/$round/run-vk/$file").Hash) {
                    throw "Changed $file in $id"
                }
            }
            $data=Get-Content "$dir/events.json" -Raw | ConvertFrom-Json
            $sent=@(Import-Csv "$dir/ticks.csv" | Where-Object phase -eq 'motion' | ForEach-Object { [long]$_.submitted100ns-$data.start })
            $samples=@(Import-Csv "$dir/display.csv" | Where-Object { [long]$_.time100ns -ge $data.start -and [long]$_.time100ns -lt $data.end })
            $times=@($samples | ForEach-Object { [long]$_.time100ns-$data.start })
            if ($sent.Count -lt 2 -or $times.Count -lt 2 -or $times[0] -gt 5000000 -or
                $data.end-$data.start-$times[-1] -gt 5000000) { throw "Incomplete motion $id" }
            # Compare all samples, including repeated colours, with submits.
            $raw.Add([pscustomobject]@{id=$id;submits100ns=$sent -join ' ';samples100ns=$times -join ' ';hash=$samples.hash -join ' '})
            [pscustomobject]@{id=$id;sent=$sent.Count;samples=$times.Count;submit95=Get-Gap95 $sent;sample95=Get-Gap95 $times}
            Write-Host "$id passed"
        }
    }
    $results | Export-Csv "$out/cadence.csv"
    $raw | Export-Csv "$out/observations.csv"
} finally { $env:KNE_WGC_ALL=$previous }

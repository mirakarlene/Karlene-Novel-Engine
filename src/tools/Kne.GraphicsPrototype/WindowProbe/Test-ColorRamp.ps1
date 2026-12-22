# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

param([Parameter(Mandatory)][string]$Root, [ValidateSet('verify','vk')][string]$Linear = 'verify',
    [string]$Report = 'colors.csv')
$ErrorActionPreference = 'Stop'
$white = [double]([regex]::Match((Get-Content "$root/$Linear.txt" -Raw),'displayWhite=([0-9.]+)').Groups[1].Value)
if ($white -lt 1) { throw 'Missing display white level' }
function ConvertTo-SrgbByte([double]$value) {
    $x = $value / $white
    if ($x -le 0.0031308) { return [math]::Round(255 * 12.92 * $x) }
    return [math]::Round(255 * (1.055 * [math]::Pow($x, 1/2.4) - 0.055))
}
$levels = 0,32,64,96,128,159,191,223,255
$summary = foreach ($mode in 'sdr','gl',$Linear) {
    $ramp = @(Import-Csv "$root/$mode/linear/display.csv")
    $rgb = @(Import-Csv "$root/$mode/rgb/display.csv")
    if (!$rgb.Count -or !$ramp.Count -or $null -eq $rgb[0].blue) { throw "$mode incomplete capture" }
    # A saturated 8-bit channel may collapse several levels into one.
    # Preserve transitions as observed, without inventing missing samples.
    ($rgb.green | Get-Unique) -join ',' | Set-Content "$root/$mode/green8.txt"
    $previous = $null
    $i = 0
    foreach ($row in $ramp) {
        if ($row.g -eq $previous) { continue }
        $previous = $row.g
        $code = ConvertTo-SrgbByte $row.g
        if ($mode -ne 'sdr' -and ([math]::Abs($code - $levels[$i]) -gt 1 -or
            [math]::Abs((ConvertTo-SrgbByte $row.b) - 255) -gt 1 -or [math]::Abs((ConvertTo-SrgbByte $row.r)) -gt 1)) {
            throw "$mode wrong level $i"
        }
        [pscustomobject]@{mode=$mode;input=$levels[$i];r=$row.r;g=$row.g;b=$row.b;normalizedGreen=$code}
        $i++
    }
    if ($i -ne $levels.Count) { throw "$mode sequence" }
}
$summary | Export-Csv "$root/$Report"
$vk = @($summary | Where-Object mode -eq $Linear)
$gl = @($summary | Where-Object mode -eq 'gl')
for ($i = 0; $i -lt $levels.Count; $i++) {
    if ([math]::Abs($vk[$i].normalizedGreen - $gl[$i].normalizedGreen) -gt 1) { throw "GL vs Vulkan at $i" }
}

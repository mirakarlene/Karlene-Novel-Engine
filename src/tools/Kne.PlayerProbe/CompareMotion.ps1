# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.2
[CmdletBinding()]
param([string]$Native="$PSScriptRoot/../../../docs/architecture/phase-9-player",
      [string]$Reference="$PSScriptRoot/../../../docs/architecture/phase-5/references/Cmotion-1280")
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing

function Test-Phase([string]$name,[string]$directory,[int]$width,[int]$height,[double]$rasterScale) {
    $first=[Drawing.Bitmap]::new((Resolve-Path "$directory/effect.png").Path)
    try {
        $second=[Drawing.Bitmap]::new((Resolve-Path "$directory/motion.png").Path)
        try {
            foreach ($frame in $first,$second) {
                if ($frame.Width -ne $width -or $frame.Height -ne $height) { throw "$name unexpected extent" }
            }
            $matched=0
            $quiet=0
            # At 125 ms the sine changes sign. Project pixel centres back
            # to shader rows before comparing neighbouring scanlines.
            for ($y=20;$y -lt [int]($height*0.55);$y++) {
                $row=[Math]::Floor(($y+0.5)*$rasterScale)
                $sign=if ($row%2 -eq 0) {1} else {-1}
                foreach ($column in 1..6) {
                    $x=[int]($width*$column/10)
                    $a=$first.GetPixel($x,$y)
                    $b=$second.GetPixel($x,$y)
                    $delta=[int]$b.R+$b.G+$b.B-$a.R-$a.G-$a.B
                    if ([Math]::Abs($delta) -le 3) { $quiet++; continue }
                    if ($sign*$delta -lt 0) { throw "$name wrong phase at $x,$y" }
                    $matched++
                }
            }
            # The frozen WPF capture is resampled at 96 DPI, so near a
            # midpoint both phases can round to the same RGB sum.
            if ($matched -eq 0 -or $quiet -gt $(if ($name -eq 'WPF') {99} else {0})) {
                throw "$name insufficient movement"
            }
            "$name matched=$matched quiet=$quiet"
        } finally { $second.Dispose() }
    } finally { $first.Dispose() }
}

# The WPF shader ran at 144 DPI. Its 682 2/3 DIP viewport was truncated
# to 1023 physical rows before the separate 96 DPI PNG capture.
Test-Phase WPF $Reference 1265 682 (1023/(2048/3))
Test-Phase Native $Native 1920 1080 1

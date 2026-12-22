# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Run in pwsh on Windows. Compare decoded BGRA pixels independently of
# session replay. Keep the three deliberate defects out of the reference set.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Pair)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path $Pair).Path
Add-Type -TypeDefinition @"
public static class ScenePixels {
    public static int[] Compare(byte[] a, byte[] b) {
        int count = 0, maximum = 0;
        for (int i = 0; i < a.Length; i += 4) {
            int delta = 0;
            for (int c = i; c < i+4; c++)
                delta = System.Math.Max(delta, System.Math.Abs(a[c]-b[c]));
            if (delta > 0) count++;
            maximum = System.Math.Max(maximum, delta);
        }
        return new[] { count, maximum };
    }
}
"@

function Read-Pixels([string]$path) {
    $bmp = [System.Drawing.Bitmap]::new($path)
    try {
        $size = [System.Drawing.Rectangle]::new(0,0,$bmp.Width,$bmp.Height)
        $data = $bmp.LockBits($size, 'ReadOnly', 'Format32bppArgb')
        try {
            if ($data.Stride -ne $bmp.Width * 4) { throw 'Unexpected bitmap layout' }
            $bytes = [byte[]]::new($data.Stride * $data.Height)
            [Runtime.InteropServices.Marshal]::Copy($data.Scan0,$bytes,0,$bytes.Length)
            return @{Width=$bmp.Width; Height=$bmp.Height; Bytes=$bytes}
        } finally { $bmp.UnlockBits($data) }
    } finally { $bmp.Dispose() }
}

function Compare-Record($id,$file,$other,$control) {
    $a = "$root/first/$id/$file"
    $b = if ($control) { "$root/first/$id/$other" } else { "$root/repeat/$id/$other" }
    $hash1 = (Get-FileHash $a).Hash
    $hash2 = (Get-FileHash $b).Hash
    $changed = $max = '-'
    if ($file.EndsWith('.png')) {
        $left = Read-Pixels $a
        $right = Read-Pixels $b
        if ($left.Width -ne $right.Width -or $left.Height -ne $right.Height) { throw "Size $id/$file" }
        $changed,$max = [ScenePixels]::Compare($left.Bytes,$right.Bytes)
        if ($control -and !$changed) { throw "Undetected defect $other" }
    }
    "$id`t$file`t$other`t$hash1`t$hash2`t$changed`t$max"
}

$rows = @(
    "scene`treference`tcompared`tfirstSHA256`tcomparedSHA256`tchangedPixels`tmaxChannel"
    foreach ($id in 'C-1280','C-960','Cmotion-1280','Cmotion-960') {
        foreach ($file in 'scene.json','session.json','dialogue.png','effect.png','motion.png','menu.png') {
            if ($file -eq 'motion.png' -and !$id.StartsWith('Cmotion')) { continue }
            Compare-Record $id $file $file $false
        }
    }
    foreach ($other in 'missing.png','shifted.png','swapped.png') {
        Compare-Record 'C-1280' 'dialogue.png' $other $true
    }
)
[IO.File]::WriteAllText("$root/comparison.tsv", ($rows -join "`n") + "`n")
foreach ($row in $rows | ConvertFrom-Csv -Delimiter "`t") {
    if ($row.reference -eq $row.compared -and $row.firstSHA256 -ne $row.comparedSHA256) {
        throw "Unstable $($row.scene)/$($row.reference). See comparison.tsv"
    }
}
'Verified two identical sets and three negative controls.'

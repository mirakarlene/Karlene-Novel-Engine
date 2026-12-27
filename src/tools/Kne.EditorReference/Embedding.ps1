# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.0
param([Parameter(Mandatory)][string]$Root)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName WindowsBase, PresentationCore
Add-Type -TypeDefinition @'
public static class PreviewPixels
{
    // Bgr32's fourth byte is padding, not a component of the desktop colour.
    public static int[] Compare(byte[] a, byte[] b, byte[] mask)
    {
        int changed = 0, outside = 0, maximum = 0;
        for (int i = 0; i < mask.Length; i++)
        {
            int diff = 0;
            for (int c = 0; c < 3; c++)
                diff = System.Math.Max(diff, System.Math.Abs(a[i*4+c] - b[i*4+c]));
            if (diff > 0) changed++;
            if (diff > 1) outside++;
            maximum = System.Math.Max(maximum, diff);
            mask[i] = (byte)System.Math.Min(255, diff * 16);
        }
        return new[] { changed, outside, maximum };
    }
}
'@

function Read-PreviewPixels([string]$path) {
    $png = [Windows.Media.Imaging.PngBitmapDecoder]::new(
        [uri](Resolve-Path -LiteralPath $path).Path, 'PreservePixelFormat', 'OnLoad')
    $image = [Windows.Media.Imaging.FormatConvertedBitmap]::new($png.Frames[0], [Windows.Media.PixelFormats]::Bgr32, $null, 0)
    $pixels = [byte[]]::new(4*$image.PixelWidth*$image.PixelHeight)
    $image.CopyPixels($pixels,4*$image.PixelWidth,0)
    return @{w=$image.PixelWidth; h=$image.PixelHeight; pixels=$pixels}
}

function Compare-Preview([string]$left,[string]$right) {
    $a = Read-PreviewPixels "$folder/$left.png"
    $b = Read-PreviewPixels "$folder/$right.png"
    if ($a.w -ne $b.w -or $a.h -ne $b.h) { throw "Size mismatch: $left / $right" }
    $mask = [byte[]]::new($a.w*$a.h)
    $diff = [PreviewPixels]::Compare($a.pixels,$b.pixels,$mask)
    $bitmap = [Windows.Media.Imaging.BitmapSource]::Create($a.w,$a.h,96,96,[Windows.Media.PixelFormats]::Gray8,$null,$mask,$a.w)
    $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $stream = [IO.File]::Create((Join-Path $folder "$left-vs-$right.png"))
    try { $encoder.Save($stream) } finally { $stream.Dispose() }
    [pscustomobject]@{left=$left;right=$right;pixels=$mask.Length;changed=$diff[0];outside1=$diff[1];maximum=$diff[2]}
}

function Get-Percentile([double[]]$values,[double]$q) {
    ($values | Sort-Object)[[int][Math]::Ceiling($values.Count*$q)-1]
}

$Root = (Resolve-Path -LiteralPath $Root).Path
$samples = [Collections.Generic.List[object]]::new()
$comparisons = foreach ($width in 1280,640) {
    $folder = Join-Path $Root "screen$width"
    $lines = Get-Content -LiteralPath "$folder/embedding.txt"
    foreach ($mode in 'native','shared') {
        Compare-Preview "$width-Vulkan-$mode-scene" "$width-OpenGL-$mode-scene"
        foreach ($api in 'Vulkan','OpenGL') {
            $name = "$width-$api-$mode"
            foreach ($path in 'GPU','WPF') {
                $paired = @($lines | Where-Object { $_ -like "$name pair=* path=$path *" })
                $visible = @($lines | Where-Object { $_ -like "$name marker=$path *" })
                if ($paired.Count -ne 60 -or $visible.Count -ne 12) { throw "Incomplete series: $name $path" }
                foreach ($pair in 0..4) {
                    if (@($paired | Where-Object { $_ -like "$name pair=$pair *" } | ForEach-Object {
                        $_.Split(' ')[3]
                    } | Sort-Object -Unique).Count -ne 12) { throw "Incomplete pair: $name $path $pair" }
                }
                $row = [ordered]@{window=$width;api=$api;mode=$mode;path=$path}
                foreach ($field in 'returnMs','flushMs','queueMs','dwmMs','ms') {
                    $series = if ($field -eq 'ms') { $visible } else { $paired }
                    $values = foreach ($line in $series) {
                        if ($line -notmatch " $field=([0-9.]+)") { throw $line }
                        [double]::Parse($Matches[1],[cultureinfo]::InvariantCulture)
                    }
                    $column = if ($field -eq 'ms') { 'markerMs' } else { $field }
                    $row["${column}50"] = (Get-Percentile $values 0.50).ToString('F5',[cultureinfo]::InvariantCulture)
                    $row["${column}95"] = (Get-Percentile $values 0.95).ToString('F5',[cultureinfo]::InvariantCulture)
                }
                $samples.Add([pscustomobject]$row)
            }
            foreach ($other in 'control','menu','end','clip') { Compare-Preview "$name-scene" "$name-$other" }
            Compare-Preview "live-$width" "$name-scene"
        }
    }
}
$samples | Export-Csv "$Root/timings.csv" -NoTypeInformation
$comparisons | Export-Csv "$Root/pixels.csv" -NoTypeInformation
"Compared $($comparisons.Count) frame pairs and $($samples.Count) measurement series."

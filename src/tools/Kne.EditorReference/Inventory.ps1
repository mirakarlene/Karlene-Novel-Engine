# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output,
      [string]$Source=(Resolve-Path "$PSScriptRoot/../..").Path,
      [string]$Inputs="$PSScriptRoot/reference/inputs.tsv",
      [string]$Catalog=$PSScriptRoot,
      [switch]$Verify)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$dest=(New-Item -ItemType Directory -Path $Output).FullName
$screens=Import-Csv "$Catalog/screens.tsv" -Delimiter "`t"
$routes=Import-Csv "$Catalog/routes.tsv" -Delimiter "`t"
$paths=@(Get-Content $Inputs | ForEach-Object {
    if ($_ -cnotmatch '^([^\t]+)\t[A-F0-9]{64}$') { throw 'Malformed input record' }
    $Matches[1]
})
foreach ($table in $screens,$routes) {
    if (($table.id | Sort-Object -Unique).Count -ne $table.Count) {throw 'Duplicate ID'}
    foreach ($row in $table) {
        foreach ($prop in $row.PSObject.Properties) {
            if ([string]::IsNullOrWhiteSpace($prop.Value)) {throw "Empty $($row.id) / $($prop.Name)"}
        }
    }
}
if (($routes.id -join ',') -cne ((1..16 | ForEach-Object { 'R{0:D2}' -f $_ }) -join ',')) {throw 'Expected R01..R16'}
foreach ($route in $routes) {
    foreach ($path in $route.inputs.Split(',')) {
        if ($path -cnotin $paths) {throw "Missing $($route.id) input $path"}
    }
    if (!($screens.Where({$route.id -cin $_.routes.Split(',')}))) {throw "Unmapped $($route.id)"}
}

$kne=(Resolve-Path "$Source/KNE").Path
$owners=@{}
$files=[Collections.Generic.SortedDictionary[string,object]]::new([StringComparer]::Ordinal)
foreach ($s in $screens) {
    if ($s.owner -ne '-' -and $s.owner -cnotin $screens.id) {throw "Missing owner: $($s.id)"}
    $owners[$s.id]=$s.owner
    foreach ($id in $s.routes.Split(',')) {
        if ($id -cnotin $routes.id) {throw "Unknown route $id"}
    }
    if (!(Test-Path -LiteralPath "$Source/KNE.Tests/$($s.test)" -PathType Leaf)) {throw "Missing $($s.test)"}
    foreach ($spec in $s.sources.Split(',')) {
        $matchesOnDisk=@(Get-ChildItem "$kne/$spec" -File | Where-Object Extension -in '.cs','.xaml')
        if (!$matchesOnDisk.Count) {throw "Missing source: $spec"}
        foreach ($f in $matchesOnDisk) {
            $key=[IO.Path]::GetRelativePath($kne,$f.FullName).Replace('\','/')
            if (!$files.ContainsKey($key)) { $files.Add($key,[Collections.Generic.List[string]]::new()) }
            $files[$key].Add($s.id)
        }
    }
}
foreach ($s in $screens) {
    $id=$s.id
    $seen=@{}
    while ($id -ne '-') {
        if ($seen[$id]) {throw "Owner cycle at $id"}
        $seen[$id]=$true
        $id=$owners[$id]
    }
}
# Enumerate the whole editor independently of the registry. A new source
# must be classified even if it creates no top-level Window.
$editor=@(Get-ChildItem "$kne/Editor" -Recurse -File -Include '*.cs','*.xaml')
foreach ($f in $editor) {
    $key=[IO.Path]::GetRelativePath($kne,$f.FullName).Replace('\','/')
    if (!$files.ContainsKey($key)) {throw "Unmapped editor file: $key"}
}
$index=[Collections.Generic.List[string]]::new()
$sites=[Collections.Generic.List[string]]::new()
$index.Add("source`tscreens`tsha256")
$sites.Add("source`tline`tkind`tname`tscreens")
# Match declarations and construction sites, not every mention of a type.
# The same partial class can own several unrelated panels. Retain all
# candidates rather than guessing which panel an event reaches at runtime.
foreach ($key in $files.Keys) {
    $text=[IO.File]::ReadAllText("$kne/$key").Replace("`r`n","`n")
    $hash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($text)))
    $ids=$files[$key] -join ','
    $index.Add("$key`t$ids`t$hash")
    $number=0
    foreach ($line in $text.Split("`n")) {
        ++$number
        if ($key.EndsWith('.xaml')) {
            if ($line -match '^\s*<(Window|UserControl|ResourceDictionary)\b') {
                $sites.Add("$key`t$number`txaml`t$($Matches[1])`t$ids")
            }
            foreach ($m in [regex]::Matches($line,'<(ContextMenu|Popup)\b|\b(?:Click|Command|KeyDown|SelectionChanged)="(\w+)"')) {
                $sites.Add("$key`t$number`tmarkup`t$($m.Groups[1].Value)$($m.Groups[2].Value)`t$ids")
            }
        } else {
            if ($line -match '\bclass (\w+)\s*:\s*(Window|UserControl|TextEditor|Panel|DockPanel|StackPanel|ScrollViewer|FrameworkElement|WelcomeAnimation)\b') {
                $sites.Add("$key`t$number`t$($Matches[2])`t$($Matches[1])`t$ids")
            }
            foreach ($m in [regex]::Matches($line,'\bnew (\w*Window|\w*Dialog|\w*View|Window|ContextMenu|Popup)\b')) {
                $type=$m.Groups[1].Value
                $siteIds=if ($type -in 'OpenFileDialog','OpenFolderDialog','SaveFileDialog') {"$ids,selectors"} else {$ids}
                $sites.Add("$key`t$number`tnew`t$type`t$siteIds")
            }
        }
    }
}
[IO.File]::WriteAllLines("$dest/sources.tsv",$index)
[IO.File]::WriteAllLines("$dest/sites.tsv",$sites)
if ($Verify) {
    # A new window inside an already mapped partial class needs review too.
    # Normalize checkout line endings, but keep order, case and source hashes.
    foreach ($name in 'sources.tsv','sites.tsv') {
        $actual=[IO.File]::ReadAllText("$dest/$name").Replace("`r`n","`n")
        $known=[IO.File]::ReadAllText("$PSScriptRoot/reference/$name").Replace("`r`n","`n")
        if ($actual -cne $known) {throw "Review $dest/$name against the 9.0a reference"}
    }
}
"Editor: $($editor.Count) files. Scope: $($files.Count) files, $($sites.Count-1) sites, $($screens.Count) surfaces, $($routes.Count) routes."

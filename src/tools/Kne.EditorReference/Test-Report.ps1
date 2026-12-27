# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$dir=(New-Item $Output -ItemType Directory).FullName
function Assert-Rejection($case,$reason,[scriptblock]$damage){
    $copy="$dir/$case"
    Copy-Item -LiteralPath "$PSScriptRoot/reference/costs" -Destination $copy -Recurse
    & $damage $copy
    try{& "$PSScriptRoot/Report.ps1" -Source $copy -Output "$dir/$case-result"}
    catch{
        if(!$_.Exception.Message.StartsWith($reason,[StringComparison]::Ordinal)){throw}
        "Rejected $case"
        return
    }
    throw "Accepted $case"
}
# Recompute the inner checksum for logical faults to reach the validation
# of the session or step itself. Never change the published manifest.
function Replace-Table($copy,$name,[string[]]$rows){
    $file="$copy/$name"
    [IO.File]::WriteAllText($file,($rows -join "`n")+"`n")
    $manifest="$copy/sha256.tsv"
    $new=foreach($line in Get-Content $manifest){
        if($line.StartsWith("$name`t")){"$name`t$((Get-FileHash $file).Hash)"}else{$line}
    }
    [IO.File]::WriteAllLines($manifest,$new)
}
Assert-Rejection incomplete 'Reference file list or hash mismatch' {
    param($copy)
    Rename-Item "$copy/ticks.csv.gz" 'missing'
}
Assert-Rejection configuration 'Unexpected session geometry' {
    param($copy)
    $rows=Get-Content "$copy/sessions.csv"
    $rows[1]=$rows[1].Replace(',950,',',700,')
    Replace-Table $copy sessions.csv $rows
}
Assert-Rejection skipped 'Route order' {
    param($copy)
    $rows=Get-Content "$copy/routes.csv"
    # Duplicate a valid observation in place of another. Count still matches.
    $rows[3]=$rows[2]
    Replace-Table $copy routes.csv $rows
}

# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output,[string]$Replay,[string]$Candidate)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$dir=(New-Item $Output -ItemType Directory).FullName
$ref="$PSScriptRoot/reference"
& "$PSScriptRoot/Test-Inventory.ps1" -Output "$dir/inventory"
& "$PSScriptRoot/Test-Review.ps1" -Path "$ref/replay" -Output "$dir/replay-tests"
& "$PSScriptRoot/Test-Report.ps1" -Output "$dir/cost-tests"

# Match the published Russian CSV decimal convention independently of
# the console language. Canonical output lines on the recording PC use CRLF.
$original=[Globalization.CultureInfo]::CurrentCulture
try{
    [Globalization.CultureInfo]::CurrentCulture=[Globalization.CultureInfo]::GetCultureInfo('ru-RU')
    & "$PSScriptRoot/Report.ps1" -Output "$dir/tables"
}finally{[Globalization.CultureInfo]::CurrentCulture=$original}
$known=Import-Csv "$ref/reproduction.tsv" -Delimiter ([char]9)
function Compare-Reference([string]$root,[string]$pattern,[string[]]$paths){
    $entries=@($known.Where({$_.file -like $pattern}))
    if(Compare-Object $entries.file $paths -CaseSensitive){throw "Different file set $pattern"}
    $report=foreach($entry in $entries){
        $path="$root/$($entry.file)"
        $hash=if($pattern -eq '*.csv'){
            $data=[IO.File]::ReadAllText($path).ReplaceLineEndings("`r`n")
            [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($data)))
        }else{(Get-FileHash -LiteralPath $path).Hash}
        [pscustomobject]@{file=$entry.file;sha256=$hash;matched=$hash -ceq $entry.sha256}
    }
    $report|Export-Csv "$dir/$($pattern.Substring(2))-hashes.csv" -NoTypeInformation
    $failed=@($report.Where({!$_.matched}))
    if($failed.Count){throw "Differences: $($failed.file -join ', ')"}
    "$($entries.Count) matching $pattern"
}
Compare-Reference "$dir/tables" '*.csv' (Get-ChildItem "$dir/tables" -File).Name
if(!$Replay -and $Candidate){throw 'Candidate verification requires live WPF results'}
if(!$Replay){'Offline only. No live WPF observations verified.';return}

# Review the live output against the committed tape even when a caller
# supplied a fresh record/replay pair agreeing with itself.
$live=(Resolve-Path -LiteralPath $Replay).Path
& "$PSScriptRoot/Review.ps1" -Path $live -Published -Candidate $Candidate
$results=([xml](Get-Content "$live/companion.trx" -Raw)).TestRun.Results.UnitTestResult
if(@($results.Where({$_.outcome -ne 'Passed'})).Count -or
   (Compare-Object (Get-Content "$live/companion.txt") $results.testName -CaseSensitive)){
    throw 'Companion TRX mismatch'
}
function Assert-TestRun($file,$name,$outcome){
    $trx=[xml](Get-Content "$live/$file.trx" -Raw)
    $cases=@($trx.TestRun.Results.UnitTestResult)
    if($cases.Count -ne 1 -or $cases[0].testName -cne "KNE.Tests.Phase9.EditorInputs.$name" -or
       $cases[0].outcome -cne $outcome){throw "Unexpected test result $file"}
}
# The fault runs must fail for the two specific reasons checked in Review.
foreach($fault in 'drop','previous'){Assert-TestRun "$fault/trace" Trace Failed}
$shots=foreach($width in 1500,1100){
    Assert-TestRun "$width/replay/trace" Trace Passed
    Assert-TestRun "$width/inspector/inspector" StaleProvider Passed
    foreach($item in Get-ChildItem "$live/$width/replay" -File -Filter '*.png'){
        "$width/replay/$($item.Name)"
    }
}
Compare-Reference $live '*.png' $shots
'WPF reproduction only. The R16 editor dependency still blocks migration acceptance.'

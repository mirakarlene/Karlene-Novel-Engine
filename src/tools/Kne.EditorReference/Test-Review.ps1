# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Path,[Parameter(Mandatory)][string]$Output)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$copy=(New-Item -ItemType Directory -Path $Output).FullName
# Copy only the small offline files. Do not copy binaries, logs or documents.
foreach($item in 'environment.json','companion.txt'){
    Copy-Item -LiteralPath "$Path/$item" -Destination $copy
}
foreach($folder in '1500/record','1500/replay','1100/record','1100/replay','drop','previous'){
    $dest=(New-Item -ItemType Directory "$copy/$folder").FullName
    foreach($item in 'before.tsv','after.tsv','events.jsonl','closed.txt','host.json','first-error.json'){
        if(Test-Path -LiteralPath "$Path/$folder/$item"){
            Copy-Item -LiteralPath "$Path/$folder/$item" -Destination $dest
        }
    }
}

function Assert-Rejection([string]$file,[scriptblock]$change,[string]$message,[switch]$Published){
    $target="$copy/$file"
    $original=[IO.File]::ReadAllBytes($target)
    try{
        & $change $target
        try{
            & "$PSScriptRoot/Review.ps1" -Path $copy -Published:$Published -WarningAction SilentlyContinue | Out-Null
        }catch{
            if(!$_.Exception.Message.Contains($message)){throw}
            "Rejected · $message"
            return
        }
        throw "Accepted damaged $file"
    }finally{
        [IO.File]::WriteAllBytes($target,$original)
    }
}

& "$PSScriptRoot/Review.ps1" -Path $copy
# The two historical runs agree on the same faulty package. Requiring a
# clean player must still reject them without modifying the reference tape.
$originalRevision=(Get-Content "$copy/environment.json" -Raw | ConvertFrom-Json).revision
try {
    & "$PSScriptRoot/Review.ps1" -Path $copy -Candidate $originalRevision -CleanPlayer
    throw 'Accepted AvalonEdit in the player'
} catch {
    if ($_.Exception.Message -cne 'Published trace mismatch 1500 step 70') {throw}
    'Rejected · historical AvalonEdit payload'
}
# A valid tape from a different revision cannot stand in for the candidate.
try {
    & "$PSScriptRoot/Review.ps1" -Path $copy -Candidate ('0' * 40)
    throw 'Accepted different candidate revision'
} catch {
    if ($_.Exception.Message -cne 'Wrong WPF baseline') {throw}
    'Rejected · different candidate revision'
}
Assert-Rejection 'environment.json' {
    param($p)
    $envInfo=Get-Content $p -Raw|ConvertFrom-Json
    $envInfo.gpuTests=$true
    $envInfo|ConvertTo-Json|Set-Content $p
} 'Wrong WPF baseline'
Assert-Rejection 'environment.json' {
    param($p)
    $envInfo=Get-Content $p -Raw|ConvertFrom-Json
    $envInfo.inputHash='0'*64
    $envInfo|ConvertTo-Json|Set-Content $p
} 'Wrong input manifest hash'
Assert-Rejection '1500/record/host.json' {
    param($p)
    $info=Get-Content $p -Raw|ConvertFrom-Json
    $info.dpi=96
    $info|ConvertTo-Json -Compress|Set-Content $p
} 'Different host 1500' -Published
$file='1500/replay/events.jsonl'
Assert-Rejection $file {param($p) (Get-Content $p | Select-Object -Skip 1) | Set-Content $p} 'Unexpected event count'
Assert-Rejection $file {
    param($p)
    $events=Get-Content $p
    $row=$events[6]|ConvertFrom-Json
    $row.EndUs=0
    $events[6]=$row|ConvertTo-Json -Compress -Depth 30
    $events|Set-Content $p
} 'Malformed step 7'
Assert-Rejection $file {
    param($p)
    $events=Get-Content $p
    $row=$events[6]|ConvertFrom-Json
    $row.State.tabs[0].answers[0].Target='line101'
    $events[6]=$row|ConvertTo-Json -Compress -Depth 30
    $events|Set-Content $p
} 'Divergence at 1500 step 7'
Assert-Rejection 'previous/first-error.json' {
    param($p)
    (Get-Content $p -Raw).Replace('late-event','timeout')|Set-Content $p
} 'Fault not detected'
Assert-Rejection 'drop/after.tsv' {param($p) Add-Content $p 'unexpected'} 'Unexpected file change'
Assert-Rejection 'companion.txt' {param($p) (Get-Content $p | Select-Object -Skip 1) | Set-Content $p} 'Incomplete companion tests'

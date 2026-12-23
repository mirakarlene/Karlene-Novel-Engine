# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Exercise observer accounting without a GPU, a live player or WGC.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output)
$ErrorActionPreference='Stop'
$root=(New-Item -ItemType Directory -Path $Output).FullName
$raw=foreach ($id in 1..4) { @{ Frame=$id; begin=$id*1000000; Phase='motion' } }
@{ mode='gl'; phases=@{'1'=1; '2'=2; '3'=3; '4'=4}; raw=$raw; start=0; end=10000000 } |
    ConvertTo-Json -Depth 4 | Set-Content "$root/budget.json"
Set-Content "$root/interval.txt" '0'
function Write-Observation([int]$last) {
    # Two distinct ids have the same colour. A repeat of id 2 and a
    # jump across id 3 must be counted separately from that collision.
    'time100ns,hash,red,frame','1100000,40,9,1','2500000,40,9,2',
        '2700000,40,9,2',"9500000,52,10,$last" | Set-Content "$root/display.csv"
}
Write-Observation 4
$result=& "$PSScriptRoot/Measure-Stamp.ps1" -Folder $root
if ($result.repeatedId -ne 1 -or $result.missing -ne 1 -or $result.sameColourNewId -ne 1) {
    throw 'Frame identity and colour accounting diverged'
}
foreach ($invalid in 0,1,5) {
    Write-Observation $invalid
    try { & "$PSScriptRoot/Measure-Stamp.ps1" -Folder $root }
    catch {
        if ($_.Exception.Message -like 'Unrecognised or out-of-order frame *') { continue }
        throw
    }
    throw "Accepted malformed capture with id $invalid"
}
'Identities, gaps, hash collisions and invalid captures passed'

# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Path,[switch]$Published,[string]$Candidate,[switch]$CleanPlayer)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if ($CleanPlayer -and !$Candidate) { throw 'CleanPlayer requires an explicit candidate commit' }
$environment=Get-Content "$Path/environment.json" -Raw | ConvertFrom-Json
$revision=& "$PSScriptRoot/Revision.ps1" $Candidate
if($environment.revision -cne $revision -or
   $environment.configuration -cne 'Release' -or $environment.profile -cne 'CI' -or
   $environment.gpuTests -isnot [bool] -or $environment.gpuTests){throw 'Wrong WPF baseline'}
# The original recorder hashed the checkout bytes. Accept either Git line
# ending for the manifest, never normalize the project files it describes.
$inputs=[IO.File]::ReadAllText("$PSScriptRoot/reference/inputs.tsv").Replace("`r`n","`n")
$expectedHashes=foreach($version in $inputs,$inputs.Replace("`n","`r`n")){
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($version)))
}
if($environment.inputHash -cnotin $expectedHashes){throw 'Wrong input manifest hash'}
$plan=@(Import-Csv "$PSScriptRoot/actions.tsv" -Delimiter ([char]9))
$routes=@($plan.route | Sort-Object -Unique)
if (($routes -join ',') -cne ((1..16 | ForEach-Object {'R{0:D2}' -f $_}) -join ',')) {throw 'Incomplete plan'}

function Read-Trace([string]$folder,[string]$failure='') {
    $rows=@(Get-Content -LiteralPath "$folder/events.jsonl" | ForEach-Object {ConvertFrom-Json -InputObject $_ -AsHashtable})
    $count=if($failure){[array]::IndexOf($plan.command,'preview')+1}else{$plan.Count}
    if($rows.Count -ne $count){throw "Unexpected event count in $folder"}
    $last=0
    for($i=0;$i -lt $count;$i++){
        $row=$rows[$i]
        $action=$row.Action
        $expected=$plan[$i]
        $outcome=if($failure -and $i -eq $count-1){$failure}else{'ok'}
        if($row.Index -ne $i+1 -or $row.StartUs -lt $last -or $row.EndUs -lt $row.StartUs -or
           $row.Result -cne $outcome -or !$row.Source -or $action.Route -cne $expected.route -or
           $action.Target -cne $expected.target -or $action.Command -cne $expected.command -or
           $action.Ready -cne $expected.ready -or ($outcome -eq 'ok' -and !$row.State)) {
            throw "Malformed step $($i+1) in $folder"
        }
        $last=$row.EndUs
        # The command and its state must match. Replay timing is measured independently.
        [void]$row.Remove('StartUs')
        [void]$row.Remove('EndUs')
        ConvertTo-Json $row -Compress -Depth 30
    }
}

function Test-Files([string]$folder,[bool]$aborted) {
    $known=Get-Content "$PSScriptRoot/reference/inputs.tsv"
    if(Compare-Object $known (Get-Content "$folder/before.tsv") -CaseSensitive){throw "Wrong inputs in $folder"}
    # A stopped worker may have synchronized D, but no user edit can
    # reach disk until the save command. Successful runs allow six edits.
    $after=Get-Content "$PSScriptRoot/reference/saved.tsv"
    if($aborted){$after=@($known)+@($after | Where-Object { $_.StartsWith('D/engine/frame-ids.json') })}
    if(Compare-Object $after (Get-Content "$folder/after.tsv") -CaseSensitive){throw "Unexpected file change in $folder"}
}

foreach($width in 1500,1100){
    $first="$Path/$width/record"
    $other="$Path/$width/replay"
    $reference=@(Read-Trace $first)
    $repeat=@(Read-Trace $other)
    if($Published -or $Candidate){
        # A newly recorded pair may agree with itself but differ from Git.
        # Reuse the same normalization that omits only absolute step times.
        $pinned="$PSScriptRoot/reference/replay/$width/record"
        $baseline=@(Read-Trace $pinned)
        if ($CleanPlayer) {
            # Only the historical R16 defect is expected to change. Check
            # its precise identity and size before updating the expectation
            # in memory. Never filter either of the two new observations.
            $index=[array]::IndexOf($plan.command,'export')
            $expected=$baseline[$index] | ConvertFrom-Json -AsHashtable
            $old=$expected.State.evidence.editorFiles
            if ($expected.Action.Route -cne 'R16' -or $old.Count -ne 1 -or
                $old[0].name -cne 'ICSharpCode.AvalonEdit.dll' -or $old[0].bytes -ne 622592) {
                throw "Unexpected historical export at $width"
            }
            $expected.State.evidence.editorFiles=@()
            $baseline[$index]=ConvertTo-Json $expected -Compress -Depth 30
        }
        if((Get-Content "$first/host.json" -Raw).Trim() -cne (Get-Content "$pinned/host.json" -Raw).Trim()){
            throw "Different host $width"
        }
        for($i=0;$i -lt $baseline.Count;$i++){
            if($baseline[$i] -cne $reference[$i]){throw "Published trace mismatch $width step $($i+1)"}
        }
    }
    for($i=0;$i -lt $reference.Count;$i++){
        if($reference[$i] -cne $repeat[$i]){throw "Divergence at $width step $($i+1)"}
    }
    foreach($name in 'host.json','after.tsv','before.tsv'){
        # Git may normalize line endings in reports. SHA-256 inside each
        # manifest still describes exact document bytes, including CRLF.
        if(((Get-Content "$first/$name") -join [char]10) -cne ((Get-Content "$other/$name") -join [char]10)){
            throw "Changed $name at $width"
        }
    }
    foreach($dir in $first,$other){
        $hostInfo=Get-Content "$dir/host.json" -Raw | ConvertFrom-Json
        if($hostInfo.Width -ne $width -or $hostInfo.Height -ne $(if($width -eq 1500){950}else{700}) -or
           (Get-Content "$dir/closed.txt" -Raw) -cne 'closed' -or (Test-Path "$dir/first-error.json")){throw "Bad session $dir"}
        Test-Files $dir $false
    }
    $export=$reference[[array]::IndexOf($plan.command,'export')] | ConvertFrom-Json
    if($export.State.evidence.ExitCode -ne 0){throw 'Player failed'}
    if($export.State.evidence.editorFiles.Count){
        Write-Warning "R16 · editor dependency in player at $width DIP: $($export.State.evidence.editorFiles.name)"
    }
    "$width DIP · $($reference.Count) actions · $($routes.Count) routes"
}
foreach($fault in 'drop','previous'){
    $dir="$Path/$fault"
    $reason=if($fault -eq 'drop'){'missing-layout'}else{'late-event'}
    $failure=Get-Content "$dir/first-error.json" -Raw | ConvertFrom-Json
    $failed=@(Read-Trace $dir $reason)
    if($failure.index -ne $failed.Count -or $failure.reason -cne $reason -or (Get-Content "$dir/closed.txt" -Raw) -cne 'closed'){
        throw "Fault not detected: $fault"
    }
    Test-Files $dir $true
    $baseline=@(Read-Trace "$Path/1500/record")
    for($i=0;$i -lt $failed.Count-1;$i++){
        if($failed[$i] -cne $baseline[$i]){throw "Earlier mismatch in $dir"}
    }
    "$reason · step $($failed.Count) · stopped"
}
$expectedTests=(Import-Csv "$PSScriptRoot/companion.tsv" -Delimiter ([char]9)).test
$actual=Get-Content "$Path/companion.txt"
if(Compare-Object $expectedTests $actual -CaseSensitive){throw 'Incomplete companion tests'}
"$($actual.Count) companion tests"

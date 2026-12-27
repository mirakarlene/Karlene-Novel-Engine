# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.2
[CmdletBinding()]
param([string]$Source="$PSScriptRoot/reference/costs",[Parameter(Mandatory)][string]$Output)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$dir=(New-Item -ItemType Directory -Path $Output).FullName
$manifest="$Source/sha256.tsv"
$files=Get-ChildItem -LiteralPath $Source -File | Where-Object Name -notin 'sha256.tsv','.gitattributes' | Sort-Object Name
$hashes=foreach($file in $files){
    # A subdirectory git archive on Windows can expand LF despite local
    # attributes. Canonicalize only CRLF in the uncompressed UTF-8 tables.
    $hash=if($file.Extension -eq '.csv'){
        $utf8=[Text.UTF8Encoding]::new($false,$true)
        $csv=$utf8.GetString([IO.File]::ReadAllBytes($file.FullName)).Replace("`r`n","`n")
        [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($utf8.GetBytes($csv)))
    }else{(Get-FileHash $file.FullName).Hash}
    "$($file.Name)`t$hash"
}
if(Compare-Object (Get-Content $manifest) $hashes -CaseSensitive){throw 'Reference file list or hash mismatch'}
function Read-Series($name){
    $file="$Source/$name.csv"
    if(Test-Path $file){Import-Csv $file;return}
    $zip=[IO.Compression.GZipStream]::new([IO.File]::OpenRead("$file.gz"),[IO.Compression.CompressionMode]::Decompress)
    $reader=[IO.StreamReader]::new($zip)
    try{ConvertFrom-Csv -InputObject $reader.ReadToEnd()}finally{$reader.Dispose()}
}
# Nearest rank for tails and paired differences of like statistics.
# A median of 10 runs is the midpoint between the two middle ranks.
function Stats([double[]]$v){
    if(!$v.Count){throw 'Empty series'}
    [array]::Sort($v)
    $n=$v.Length
    [pscustomobject]@{
        n=$n; min=$v[0];p50=($v[[math]::Floor(($n-1)/2)]+$v[[math]::Floor($n/2)])/2
        p95=$v[[math]::Ceiling($n*.95)-1];p99=$v[[math]::Ceiling($n*.99)-1];max=$v[-1]
        over20=$v.Where({$_ -gt 20000}).Count
    }
}
function Pairs($rows,$field){
    if($rows.Count -ne 10){throw 'Need five pairs'}
    $left=@{};$right=@{}
    foreach($row in $rows){
        if($row.trial -notmatch '^([1-5])-([ab])$'){throw $row.trial}
        $table=if($Matches[2] -eq 'a'){$left}else{$right}
        $table.Add([int]$Matches[1],[double]$row.$field)
    }
    $delta=foreach($n in 1..5){$right[$n]-$left[$n]}
    $d=Stats $delta
    [pscustomobject]@{width=$rows[0].width;operation=$rows[0].command;metric=$field
        median=(Stats $rows.$field).p50;minDelta=$d.min;medianDelta=$d.p50;maxDelta=$d.max
        a=(1..5|ForEach-Object {$left[$_]}) -join ' ';b=(1..5|ForEach-Object {$right[$_]}) -join ' '}
}
$routes=Read-Series routes
$plan=Import-Csv "$PSScriptRoot/actions.tsv" -Delimiter "`t"
$primary=2,28,12,14,67,78,52,54,7,40,55,57,58,77,47,69
$sessions=Read-Series sessions
if($routes.Count -ne 1420 -or $sessions.Count -ne 20){throw 'Routes'}
if(@($sessions|Group-Object width,trial).Count -ne 20){throw 'Duplicate session'}
$steps=@(0..7)+@(10..17)+@(78,18,19,8,21,27,28,29)+@(31..69)+@(71..77)+79
$extra=@{0='R12/startup';78='R06/pan';79='R12/shutdown'}
foreach($s in $sessions){
    if($s.width -notin '1500','1100' -or $s.height -ne $(if($s.width -eq '1500'){950}else{700}) -or
       [double]$s.dpi -le 0 -or [double]$s.clientWidth -le 0 -or [double]$s.clientHeight -le 0){
        throw "Unexpected session geometry $($s.trial)"
    }
    $pass=$routes.Where({$_.width -eq $s.width -and $_.trial -eq $s.trial})
    if(($pass.step -join ',') -ne ($steps -join ',')){throw "Route order $($s.trial)"}
    foreach($row in $pass){
        $i=[int]$row.step
        $key=if($extra.ContainsKey($i)){$extra[$i]}else{
            $expected=$plan[$i-1]
            "$($expected.route)/$($expected.command)"
        }
        if("$($row.route)/$($row.command)" -cne $key -or [long]$row.us -lt 0){throw "Route step $i"}
    }
}
foreach($width in 1500,1100){
    $geometry=@($sessions.Where({$_.width -eq $width}) | Group-Object clientWidth,clientHeight,dpi,tier)
    if($geometry.Count -ne 1 -or $geometry[0].Count -ne 10){throw "Mixed sessions $width"}
}
$results=foreach($w in 1500,1100){
    $one=$routes.Where({$_.width -eq $w})
    foreach($g in ($one|Group-Object step)){
        $row=$g.Group[0]
        $r=Pairs $g.Group us
        $r|Add-Member -NotePropertyMembers @{step=$row.step;route=$row.route;primary=([int]$row.step -in $primary)
            bytes=(Stats $g.Group.uiBytes).p50;cpu=(Stats $g.Group.cpuUs).p50} -PassThru
    }
}
if($results.Where({$_.primary}).Count -ne 32){throw 'Primary coverage'}
# Add-Member uses hash tables. Fix column order across PowerShell processes.
$results | Select-Object width,route,step,operation,primary,metric,median,minDelta,medianDelta,maxDelta,a,b,bytes,cpu |
    Export-Csv "$dir/routes.csv" -NoTypeInformation
$short=Read-Series short
if($short.Count -ne 2*5*2*7*120){throw 'Short operations'}
$series=foreach($g in ($short|Group-Object width,trial,command)){
    $s=$g.Group
    if($s[0].width -notin '1500','1100' -or $s[0].command -notin 'select','move','pan','zoom','undo','scroll','inspector'){throw $g.Name}
    if(($s.index -join ',') -ne (1..120 -join ',')){throw $g.Name}
    Stats $s.us|Add-Member -NotePropertyMembers @{width=$s[0].width;trial=$s[0].trial;command=$s[0].command
        bytes=(Stats $s.uiBytes).p50;observer=(Stats $s.observedUs).p50;updates=($s.layouts|Measure-Object -Sum).Sum} -PassThru
}
$series | Select-Object width,trial,command,n,min,p50,p95,p99,max,over20,bytes,observer,updates |
    Export-Csv "$dir/short.csv" -NoTypeInformation
$summary=foreach($g in ($series|Group-Object width,command)){
    foreach($field in 'p50','p95','p99','max','over20','observer','bytes','updates'){Pairs $g.Group $field}
}
$summary|Export-Csv "$dir/paired.csv" -NoTypeInformation
$graph=Read-Series graph
if(@($graph.geometry|Sort-Object -Unique).Count -ne 1 -or @($graph.document|Sort-Object -Unique).Count -ne 1){throw 'Graph differs'}
foreach($name in 'sections','undo'){
    $parts=Read-Series $name
    foreach($trial in 'direct','batch'){
        $links=@($parts.Where({$_.trial -eq $trial -and $_.section -eq 'RenderCanvasLinks'}))
        if($links.Count -ne 1 -or [int]$links[0].calls -lt 1){throw "Missing link measurements $name/$trial"}
    }
}
foreach($entry in @{graph=3;costs=7;scale=8;lifetime=48;history=140;idle=4;load=8;drain=8}.GetEnumerator()){
    if((Read-Series $entry.Key).Count -ne $entry.Value){throw $entry.Key}
}

function Interval([double[]]$times,$stage){
    if($times.Count -lt 2){throw "Too few $stage"}
    $values=for($i=1;$i -lt $times.Count;$i++){
        if($times[$i] -lt $times[$i-1]){throw "Time reversal $stage"}
        $times[$i]-$times[$i-1]
    }
    Stats $values | Add-Member -NotePropertyMembers @{stage=$stage;seconds=$seconds;trial=$trial} -PassThru
}
$ticks=Read-Series ticks
$display=Read-Series display
$counts=[Collections.Generic.List[object]]::new()
$outliers=[Collections.Generic.List[object]]::new()
$frames=foreach($seconds in 10,90){
    foreach($trial in 'motion-capture','motion-plain','desktop-capture','desktop-plain'){
        $callbacks=$ticks.Where({$_.trial -eq $trial -and $_.seconds -eq $seconds})
        $changed=$callbacks.Where({$_.changeUs -ne ''})
        $previous=-1
        foreach($c in $callbacks){
            $frame=[int]$c.frame
            if($frame -lt $previous -or ($previous -ge 0 -and (($frame -ne $previous) -ne ($c.changeUs -ne '')))){
                throw "Invalid frame $trial/$seconds/$frame"
            }
            $previous=$frame
        }
        $inactive=$callbacks.Where({$_.active -ne 'True' -or $_.visible -ne 'True'}).Count
        if([long]$callbacks[0].us -lt 0 -or [long]$callbacks[-1].us -ge $seconds*1e6){throw 'Callback outside measurement'}
        Interval $callbacks.us 'callback'
        Interval $changed.changeUs 'change'
        Stats $callbacks.queueUs | Add-Member -NotePropertyMembers @{stage='queue';seconds=$seconds;trial=$trial} -PassThru
        $dropped=$null
        if($trial -eq 'desktop-capture'){
            $p=$display.Where({$_.seconds -eq $seconds})
            if(@($p.chain|Sort-Object -Unique).Count -ne 1){throw 'Inspect swap chains'}
            $shown=$p.Where({$_.dropped -eq '0'})
            $dropped=$p.Count-$shown.Count
            Interval $p.us 'present'
            # Use only consecutive non-dropped presentations inside the
            # recording. Rendering callbacks have no shared present ID.
            foreach($metric in 'readyMs','displayMs'){
                $stamp=foreach($item in $shown){
                    if(!$item.$metric -or [double]$item.$metric -le 0){throw "Invalid $metric"}
                    [math]::Round([double]$item.us+1000*[double]$item.$metric)
                }
                Interval $stamp ($metric.Replace('Ms',''))
                if($metric -eq 'displayMs'){
                    # Preserve a time-based neighbourhood. The nearest UI
                    # callback is not necessarily the source of this present.
                    $peak=1
                    for($i=2;$i -lt $stamp.Length;$i++){
                        if(($stamp[$i]-$stamp[$i-1]) -gt ($stamp[$peak]-$stamp[$peak-1])){$peak=$i}
                    }
                    $recent=$callbacks.Where({[long]$_.us -ge $stamp[$peak-1]-40000 -and [long]$_.us -le $stamp[$peak]+40000})
                    $outliers.Add([pscustomobject]@{
                        seconds=$seconds;startUs=$stamp[$peak-1];endUs=$stamp[$peak]
                        gapUs=$stamp[$peak]-$stamp[$peak-1];localCallbacks=$recent.Count
                        queueMaxUs=(Stats $recent.queueUs).max
                        g0=[int]$recent[-1].g0-[int]$recent[0].g0
                        g2=[int]$recent[-1].g2-[int]$recent[0].g2
                    })
                }
            }
        }
        $counts.Add([pscustomobject]@{seconds=$seconds;trial=$trial;inactive=$inactive
            missed=$seconds*60-$changed.Count;unchanged=$callbacks.Count-$changed.Count;dropped=$dropped
            g0=[int]$callbacks[-1].g0-[int]$callbacks[0].g0;g2=[int]$callbacks[-1].g2-[int]$callbacks[0].g2})
    }
}
$frames | Select-Object trial,seconds,stage,n,min,p50,p95,p99,max,over20 |
    Export-Csv "$dir/frames.csv" -NoTypeInformation
$counts|Export-Csv "$dir/counts.csv" -NoTypeInformation
$outliers|Export-Csv "$dir/outliers.csv" -NoTypeInformation

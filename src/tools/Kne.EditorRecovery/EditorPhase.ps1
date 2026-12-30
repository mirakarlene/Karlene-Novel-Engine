# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
# Invoked by MeasureEditor after the bijective QPC match, outside the timed run.
param($Report,$Info,$Frames,$Present,$Variant,$Pair)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$clock=@(Import-Csv "$Report/dwm.csv")
if($clock.Count -ne $Frames.Count){throw "Missing clock samples $Report"}
$unit=$Info.frequency/1000.0
$last=-1
$previousTime=$previousPresent=$previousComplete=0.0
$previousShort=$false
$priorBlank=0
$rows=for($i=0;$i -lt $Frames.Count;$i++){
    $f=$Frames[$i]
    $d=$clock[$i]
    $p=$Present[$i]
    $q=[long]$p.QPCTime
    if($i -gt 0 -and $q -le [long]$Present[$i-1].QPCTime){throw "Unordered Present $i in $Report"}
    $period=[long]$d.period
    $submitted=[long]$f.submitted
    if([long]$d.submitted -ne $submitted -or [long]$d.draw -lt [long]$f.ready -or
       [long]$d.draw -gt $submitted -or [long]$d.read -lt $submitted -or
       $period -le 0 -or [long]$d.blank -le 0 -or [long]$d.compose -le 0 -or
       [math]::Abs($submitted-[long]$d.blank) -gt $unit*500 -or
       ($Info.phase -ge 0 -and ([long]$d.deadline -le 0 -or [long]$d.deadline -gt [long]$d.draw))){
        throw "Invalid DWM sample $i in $Report"
    }
    # The sample is taken immediately after Draw, not at scan-out. Blank
    # can be in the future. Project it in BOTH directions onto the QPC grid.
    $offset=(($q-[long]$d.blank)%$period+$period)%$period
    $shown=[int]$p.Dropped -eq 0 -and [double]$p.msUntilDisplayed -gt 0
    $end=$q+[double]$p.msUntilRenderComplete*$unit
    $stage='none'
    $gap=$residual=$late=$null
    $paired=$blankLong=$false
    $scanDistance=$null
    if($shown){
        $display=$q+[double]$p.msUntilDisplayed*$unit
        $residual=[math]::Abs([math]::IEEERemainder($display-[long]$d.blank,$period))/$unit
        $late=($offset+[double]$p.msUntilDisplayed*$unit) -gt 1.5*$period
        $scanDistance=($display-[long]$d.blank)/$period
        if($last -ge 0){
            $gap=($display-$previousTime)/$unit
            $blankLong=([long]$d.blank-$priorBlank) -gt 20*$unit
            # Classify the first boundary with a >20ms gap between the
            # same two shown frames. This is not a GPU stall attribution.
            if($gap -gt 20){
                $stage=if($i-$last -gt 1){'drop'}
                       elseif($q-$previousPresent -gt 20*$unit){'present'}
                       elseif($end-$previousComplete -gt 20*$unit){'render'}
                       else{'display'}
                $paired=$previousShort
            }
            $previousShort=$gap -lt 12
        }
        $priorBlank=[long]$d.blank
        $last=$i
        $previousTime=$display
        $previousPresent=$q
        $previousComplete=$end
    }
    [pscustomobject]@{
        # Assign an interval to the window of the later input, even if its
        # predecessor is across the boundary. Never drop boundary spikes.
        segment=[math]::Floor(([long]$f.input-$Info.start)/($unit*10000))
        # A linear average would put samples at 99% and 1% in the
        # middle of the scan instead of close to the boundary.
        cos=[math]::Cos(2*[math]::PI*$offset/$period)
        sin=[math]::Sin(2*[math]::PI*$offset/$period)
        bin=[math]::Floor(10*$offset/$period)
        shown=$shown;late=$late;gap=$gap;stage=$stage;shortBeforeLong=$paired
        blankLong=$blankLong;scanDistance=$scanDistance
        residual=$residual;sampleMs=([long]$d.read-$submitted)/$unit
        wait=([long]$d.draw-[long]$f.ready)/$unit
        draw=($q-[long]$d.draw)/$unit
        period=$period/$unit
        overshoot=if($Info.phase -ge 0){([long]$d.draw-[long]$d.deadline)/$unit}
    }
}
$rows|Group-Object bin|ForEach-Object {
    $b=$_.Group
    [pscustomobject]@{
        api=$Info.api;variant=$Variant;pair=$Pair;phase=$Info.phase;bin=$_.Name;submitted=$b.Count
        shown=$b.Where({$_.shown}).Count;late=$b.Where({$_.late}).Count
        long=$b.Where({$_.stage -ne 'none'}).Count
    }
}|Export-Csv "$Report/bins.csv" -NoTypeInformation
$rows|Group-Object segment|ForEach-Object {
    $b=$_.Group
    $samples=@($b.Where({$null -ne $_.gap}))
    $cos=($b|Measure-Object cos -Average).Average
    $sin=($b|Measure-Object sin -Average).Average
    $length=[math]::Sqrt($cos*$cos+$sin*$sin)
    [pscustomobject]@{
        api=$Info.api;variant=$Variant;pair=$Pair;phase=$Info.phase;segment=$_.Name
        submitted=$b.Count;intervals=$samples.Count
        phasePercent=if($length -gt .001){[math]::Round((100+50*[math]::Atan2($sin,$cos)/[math]::PI)%100,2)}
        concentration=[math]::Round($length,4)
        short=$samples.Where({$_.gap -lt 12}).Count
        long=$samples.Where({$_.gap -gt 20}).Count
        p95=if($samples.Count){Quantile $samples.gap .95}
        p99=if($samples.Count){Quantile $samples.gap .99}
    }
}|Export-Csv "$Report/windows.csv" -NoTypeInformation
$visible=@($rows.Where({$_.shown}))
[pscustomobject]@{
    api=$Info.api;variant=$Variant;pair=$Pair;phase=$Info.phase
    mode=($Present.PresentMode|Sort-Object -Unique) -join '|'
    period=Quantile $rows.period .5
    future=$clock.Where({[long]$_.blank -gt [long]$_.submitted}).Count
    sampleP95=Quantile $rows.sampleMs .95
    waitP95=Quantile $rows.wait .95;drawToPresentP95=Quantile $rows.draw .95
    overshootP95=if($Info.phase -ge 0){Quantile $rows.overshoot .95}
    residualP95=Quantile $visible.residual .95
    late=$visible.Where({$_.late}).Count
    short=$visible.Where({$null -ne $_.gap -and $_.gap -lt 12}).Count
    shortBeforeLong=$visible.Where({$_.shortBeforeLong}).Count
    oneAfterBlank=$visible.Where({[math]::Abs($_.scanDistance-1) -lt .1}).Count
    longBlank=$visible.Where({$_.blankLong}).Count
    longBoth=$visible.Where({$_.blankLong -and $_.stage -ne 'none'}).Count
    longDrop=$visible.Where({$_.stage -eq 'drop'}).Count
    longPresent=$visible.Where({$_.stage -eq 'present'}).Count
    longRender=$visible.Where({$_.stage -eq 'render'}).Count
    longDisplay=$visible.Where({$_.stage -eq 'display'}).Count
}|Export-Csv "$Report/phase.csv" -NoTypeInformation

# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Source,[Parameter(Mandatory)][string]$Output,
    [int[]]$Adapters=@(0,1),[switch]$Archive,[switch]$Replay)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
[Threading.Thread]::CurrentThread.CurrentCulture=[cultureinfo]::InvariantCulture
$dest=(New-Item $Output -ItemType Directory).FullName
if ($Replay) {
    if ($Archive -or (Get-FileHash "$Source/raw.zip").Hash -ne (Get-Content "$Source/raw.sha256" -Raw).Trim()) {
        throw 'Invalid replay options or digest'
    }
    Expand-Archive -LiteralPath "$Source/raw.zip" -DestinationPath "$dest/raw"
    $Source="$dest/raw"
}
$rows=[Collections.Generic.List[object]]::new()
$summary=foreach ($index in $Adapters) {
    $expectedKey=$null
    foreach ($mode in 'restart','surfaces','reopen','create','show','two','small') {
        $id="$mode-$index"
        $dir="$Source/$id"
        $r=Get-Content "$dir/report.json" -Raw -Encoding UTF8|ConvertFrom-Json
        $samples=@(Get-Content "$dir/adapters.jsonl" -Encoding UTF8|ForEach-Object { $_|ConvertFrom-Json })
        $trace=Get-Content "$Source/$id.log" -Encoding UTF8
        $game=$mode -in 'restart','surfaces','reopen'
        $count=if ($game) { 90 } else { 20 }
        $chains=$r.Created.chain
        if (!$r.Balanced -or $r.scenario -ne $mode -or $r.cycles -ne $count -or
            $r.Created.device -ne 1 -or $r.Released.device -ne 1 -or $chains -ne $r.Released.chain -or
            ($mode -eq 'restart' -and $chains -ne 1) -or ($mode -eq 'surfaces' -and $chains -notin 1..181) -or
            ($mode -notin 'restart','surfaces' -and $chains -ne $count) -or
            ($game -and ($r.faults -or $r.sessions -ne 90 -or $r.reads -ne 180))) { throw "Invalid lifecycle $id" }
        $device=@($trace -match '^Vulkan .* id=')
        $swaps=@($trace -match '^swap=')
        if ($device.Count -ne 1 -or $device[0] -notmatch '^Vulkan (.+) id=' -or $swaps.Count -ne $chains) {
            throw "Missing device or chain log $id"
        }
        $name=$matches[1]
        $images=0
        foreach ($swap in $swaps) {
            if ($swap -notmatch ' FIFO images=(\d+) ') { throw "Expected FIFO $id" }
            $images+=[int]$matches[1]
        }
        if (!$game -and ($r.info.Adapter -ne $name -or $images -ne $r.info.Images*$count -or
            $r.info.Width -ne $(if ($mode -eq 'small') {640} else {1280}) -or
            $r.info.Height -ne $(if ($mode -eq 'small') {360} else {720}))) { throw "Changed control $id" }
        $sequence=@('before-0')
        $marks=if ($game) {1,5,30,60,90} else {1,5,20}
        foreach ($i in $marks) {
            $end=if ($mode -eq 'reopen' -or ($game -and $i -eq 90)) {'closed'} else {'retained'}
            $sequence+="playing-$i","$end-$i"
        }
        $sequence+="disposed-$count","idle1-$count","idle5-$count"
        if ($sequence.Count -ne $samples.Count) { throw "Missing sample $id" }
        $last=-1L
        $previous=0
        $keys=($samples[0].rows.key|Sort-Object) -join ','
        for ($j=0; $j -lt $samples.Count; $j++) {
            $s=$samples[$j]
            if ("$($s.phase)-$($s.cycle)" -ne $sequence[$j] -or $s.at -le $last -or
                $s.frequency -ne $samples[0].frequency -or $s.frequency -le 0 -or
                $s.chains -lt $previous -or $s.chains -gt $chains -or
                (($s.rows.key|Sort-Object) -join ',') -ne $keys) { throw "Discontinuous series $id $j" }
            $last=$s.at
            $previous=$s.chains
            # The current matrix requires distinct adapter names. Never
            # assign a counter by assuming DXGI and Vulkan ordinals match.
            $selected=@($s.rows|Where-Object adapter -eq $name)
            if ($selected.Count -ne 1 -or ($expectedKey -and $selected[0].key -ne $expectedKey)) {
                throw "Ambiguous adapter $id"
            }
            $expectedKey=$selected[0].key
            foreach ($gpu in $s.rows) {
                if ($gpu.key -eq $expectedKey -and ($null -eq $gpu.adapterShared -or $null -eq $gpu.local -or
                    ($s.phase -eq 'playing' -and ($null -eq $gpu.shared -or $null -eq $gpu.committed)))) {
                    throw "Missing active counter $id $j"
                }
                $rows.Add([pscustomobject]@{
                    run=$id;phase=$s.phase;cycle=$s.cycle;chains=$s.chains;adapter=$gpu.adapter;outputs=$gpu.outputs
                    selected=($gpu.key -eq $expectedKey);shared=$gpu.shared;committed=$gpu.committed;dedicated=$gpu.dedicated
                    adapterShared=$gpu.adapterShared;local=$gpu.local;nonlocal=$gpu.nonlocal;ws=$s.ws;private=$s.priv
                })
            }
        }
        if ($previous -ne $chains -or ($samples[-1].at-$samples[-3].at)/$samples[-1].frequency -lt 4.9) {
            throw "Incomplete idle interval $id"
        }
        $first=$samples[0].rows|Where-Object key -eq $expectedKey
        $end=$selected[0]
        # Never subtract an estimated leak from a measured value. Flag
        # incompatible counters and preserve missing post-close instances.
        [pscustomobject]@{
            run=$id;adapter=$name;outputs=$end.outputs;chains=$chains;images=$images;processShared=$end.shared
            adapterBefore=$first.adapterShared;adapterAfter=$end.adapterShared;committed=$end.committed
            local=$end.local;nonlocal=$end.nonlocal
            exceedsAdapter=$(if ($null -ne $end.shared) { $end.shared -gt $end.adapterShared })
        }
        if ($Archive) {
            $path=(New-Item "$dest/raw/$id" -ItemType Directory -Force).FullName
            Copy-Item "$dir/report.json","$dir/adapters.jsonl" $path
            $device+$swaps|Set-Content "$path.log" -Encoding UTF8
        }
    }
}
$rows|Export-Csv "$dest/samples.csv" -NoTypeInformation -Encoding UTF8
$summary|Export-Csv "$dest/idle.csv" -NoTypeInformation -Encoding UTF8
if ($Archive) {
    Compress-Archive "$dest/raw/*" "$dest/raw.zip"
    (Get-FileHash "$dest/raw.zip").Hash|Set-Content "$dest/raw.sha256" -Encoding ASCII
}

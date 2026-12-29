# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output,[Parameter(Mandatory)][string]$Matrix)
$ErrorActionPreference='Stop'
$root=(New-Item $Output -ItemType Directory).FullName
$src=(Resolve-Path "$PSScriptRoot/../..").Path
$game="$root/scene"
Copy-Item -LiteralPath "$Matrix/Сцена без специального допуска" -Destination $game -Recurse
foreach ($fixture in 'console-embedded','Контроль A-full') {
    Copy-Item -LiteralPath "$Matrix/$fixture" -Destination "$root/$fixture" -Recurse
}
# This explicit build is separate from distributed source archives. Both the
# normal player and the probe use the same underlying SurfaceHost.
dotnet publish "$src/KNE.Player.Native" -c Release -r win-x64 --self-contained false -p:KnePlayerAcceptance=true -o "$root/probe"
if ($LASTEXITCODE) { throw 'Could not build the recovery probe' }

$pixels=@{}
function Test-Recovery($api,$fault,$order,$replays,[switch]$Stop) {
    $info=[Diagnostics.ProcessStartInfo]::new("$root/probe/KNE.Player.Native.exe")
    $info.UseShellExecute=$false
    $info.CreateNoWindow=$true
    $info.RedirectStandardOutput=$info.RedirectStandardError=$true
    $info.Environment['KNE_ACCEPTANCE_FAULT']=$fault
    $target=$game
    $flag='--verify-scene'
    $turns=41
    switch ($fault) {
        'console' { $target="$root/console-embedded"; $flag='--verify-console'; $turns=2 }
        'slots' { $target="$root/Контроль A-full"; $flag='--verify-pages'; $turns=5 }
        'input' { $target="$root/Контроль A-full"; $flag='--verify-full'; $turns=22 }
    }
    foreach ($arg in $target,$api,$flag) { $info.ArgumentList.Add($arg) }
    $process=[Diagnostics.Process]::Start($info)
    try {
        $stdout=$process.StandardOutput.ReadToEndAsync()
        $stderr=$process.StandardError.ReadToEndAsync()
        if (!$process.WaitForExit(45000)) {
            $process.Kill($true)
            $process.WaitForExit()
            throw "Timeout $api $fault"
        }
        $log=$stdout.Result
        [IO.File]::WriteAllText("$root/$api-$fault.log",$log+$stderr.Result)
        $attempts=[regex]::Matches($log,'candidate \d+ (\w+)') | ForEach-Object { $_.Groups[1].Value }
        if (($attempts -join ',') -ne $order -or [regex]::Matches($log,'replay \d+ ').Count -ne $replays) {
            throw "Unexpected recovery sequence $api $fault"
        }
        if ($Stop) {
            if (!$process.ExitCode -or $stderr.Result -notmatch 'OutputUnavailable') { throw "Expected terminal fault $api $fault" }
        } elseif ($process.ExitCode -or $log -notmatch "closed $turns\b" -or
                   ($turns -eq 41 -and [regex]::Matches($log,'transition-complete').Count -ne 9)) { throw "Incomplete route $api $fault" }
        $workers=[regex]::Matches($log,'worker-start (\d+)')
        if ($workers.Count -ne [int]($fault -ne 'none')) { throw 'Repeated or missing worker' }
        foreach ($child in $workers) {
            $id=$child.Groups[1].Value
            if ($log -notmatch "worker-exit $id 0" -or (Get-Process -Id $id -ErrorAction Ignore)) { throw "Worker $id survived" }
        }
        $digest=''
        # Compare every replay, including the first frame after crossing
        # from Vulkan to OpenGL. Always compare with that backend's control.
        $bands=[regex]::Matches($log,'pixels (\w+) (\d+x\d+ [0-9A-F]{64})')
        if ($turns -eq 41 -and (!$Stop -or $replays) -and $bands.Count -ne [Math]::Max(1,$replays)) {
            throw "Missing frame $api $fault"
        }
        foreach ($sample in $bands) {
            $backend=$sample.Groups[1].Value
            $digest=$sample.Groups[2].Value
            if ($fault -in 'ok','reserve') { $pixels[$backend]=$digest }
            elseif ($pixels[$backend] -ne $digest) { throw "Different restored pixels $api $fault" }
        }
        [pscustomobject]@{api=$api;fault=$fault;devices=$order;replays=$replays;workers=$workers.Count;exit=$process.ExitCode;readbacks=$bands.Count;band=$digest} |
            Export-Csv "$root/recovery.csv" -NoTypeInformation -Append
        "Passed $api $fault"
    } finally { $process.Dispose() }
}
Test-Recovery Auto ok Vulkan 0
Test-Recovery Auto reserve 'Vulkan,OpenGL' 0
Test-Recovery Auto none 'Vulkan,OpenGL' 0 -Stop
foreach ($api in 'Vulkan','OpenGL') {
    Test-Recovery $api surface $api 1
    Test-Recovery $api once "$api,$api" 1
}
Test-Recovery Auto switch 'Vulkan,Vulkan,Vulkan,Vulkan,OpenGL' 4
Test-Recovery Auto exhaust 'Vulkan,Vulkan,Vulkan,Vulkan,OpenGL' 0 -Stop
Test-Recovery Vulkan repeat 'Vulkan,Vulkan,Vulkan,Vulkan' 3 -Stop
Test-Recovery OpenGL repeat 'OpenGL,OpenGL' 1 -Stop
foreach ($api in 'Vulkan','OpenGL') {
    foreach ($case in 'input','slots','console') { Test-Recovery $api $case "$api,$api" 1 }
}

# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output,[switch]$Gpu,[switch]$Endurance,[string]$PublishedPlayer,
      [switch]$SampleChurn)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if (!$IsWindows) { throw 'Windows x64 is required' }
$dir=(New-Item $Output -ItemType Directory).FullName
$src=(Resolve-Path "$PSScriptRoot/../..").Path
$project=Join-Path $dir 'Контроль A-min'
$utf=[Text.UTF8Encoding]::new($false)
Copy-Item -LiteralPath "$src/KNE.Tests/Compatibility/Fixtures/A" -Destination $project -Recurse
foreach ($name in 'engine/game.json','game/scenes/main.krl') {
    $source=Join-Path "$src/KNE.Tests/Phase8/A-min" (Split-Path $name -Leaf)
    $text=[IO.File]::ReadAllText($source).Replace("`r`n","`n").TrimEnd([char]10)
    [IO.File]::WriteAllText("$project/$name",$text,$utf)
}
function Get-ProjectFiles([string]$root = $project) {
    Get-ChildItem -LiteralPath $root -File -Recurse -Force | Sort-Object FullName | ForEach-Object {
        $_.FullName + ' ' + (Get-FileHash -LiteralPath $_.FullName).Hash
    }
}
$before=Get-ProjectFiles
if($SampleChurn){
    if(!$Gpu){throw 'SampleChurn requires Gpu'}
    $counter=[IO.File]::ReadAllText("$PSScriptRoot/../Kne.Baseline/GpuMemory.cs")
    Add-Type -TypeDefinition ("using System; using System.Collections.Generic;`n"+$counter.Replace('internal static','public static'))
}
if ($Gpu) {
    # The existing fixture writer also verifies the reviewed A-full digest.
    # A new empty directory ensures no real profile or source project is used.
    $full=Join-Path $dir 'Контроль A-full'
    $previous=$env:KNE_FULL_ROUTE_COPY
    try {
        $env:KNE_FULL_ROUTE_COPY=$full
        dotnet test "$src/KNE.Tests" -c Release --filter 'FullyQualifiedName~FullRouteTests.ReviewedRoute'
        if ($LASTEXITCODE -or !(Test-Path "$full/project.json")) { throw 'Cannot prepare A-full' }
    } finally { $env:KNE_FULL_ROUTE_COPY=$previous }
    $original=Get-ProjectFiles $full
    $media=Join-Path $dir 'Мультимедиа'
    Copy-Item -LiteralPath $full -Destination $media -Recurse
    dotnet run --project "$src/tools/Kne.PlayerProbe" -c Release -- --movie "$media/game/probe.avi"
    if ($LASTEXITCODE) { throw 'Cannot prepare media' }
    $script=@'
function main()
    set_text_speed(0)
    play_music('game/probe.wav')
    play_sound('game/probe.wav')
    d(nil, 'Звук')
    stop_music()
    stop_audio('sfx')
    show_video('game/probe.avi')
    d(nil, 'После видео')
    kne_end('menu', '')
end
'@
    [IO.File]::WriteAllText("$media/game/scenes/main.krl", $script, $utf)
    $churn=Join-Path $dir 'Смена ресурсов'
    Copy-Item -LiteralPath "$src/KNE.Tests/Compatibility/Fixtures/C" -Destination $churn -Recurse
    dotnet run --project "$src/tools/Kne.PlayerProbe" -c Release --no-build -- --images "$churn/game"
    if ($LASTEXITCODE) { throw 'Cannot prepare images' }
    $last=if ($Endurance) {399} else {79}
    $lines=foreach ($i in 0..$last) {
        "    background('game/change$($i%20).png')"
        "    d(nil, 'Кадр $i')"
    }
    $churnScript="function main()`n    set_text_speed(0)`n    show_character('game/actor.png', 'right')`n$($lines -join "`n")`n    kne_end('menu', '')`nend"
    [IO.File]::WriteAllText("$churn/game/scenes/main.krl",$churnScript,$utf)
    $invalidData=Join-Path $dir 'Путь вне data'
    Copy-Item -LiteralPath "$src/KNE.Tests/Compatibility/Fixtures/C" -Destination $invalidData -Recurse
    [IO.File]::WriteAllText("$invalidData/game/scenes/main.krl", "function main()`n    write_text_file('../saves/test', 'bad')`nend",$utf)
    $invalidSound=Join-Path $dir 'Повреждённый звук'
    Copy-Item -LiteralPath $media -Destination $invalidSound -Recurse
    [IO.File]::WriteAllText("$invalidSound/game/probe.wav","invalid",$utf)
    $corrupt=Join-Path $dir 'Повреждённое видео'
    Copy-Item -LiteralPath $media -Destination $corrupt -Recurse
    [IO.File]::WriteAllText("$corrupt/game/probe.avi","invalid",$utf)
    [IO.File]::WriteAllText("$corrupt/game/scenes/main.krl", "function main()`n    show_video('game/probe.avi')`nend",$utf)
    foreach ($kind in 'embedded','window','terminal') {
        $case=Join-Path $dir "console-$kind"
        Copy-Item -LiteralPath "$src/KNE.Tests/Compatibility/Fixtures/C" -Destination $case -Recurse
        [IO.File]::WriteAllText("$case/engine/game.json",'{"main_menu":true,"debug_enabled":true,"auto_save":false}',$utf)
        [IO.File]::WriteAllText("$case/engine/performance.json",(@{console_mode=$kind;console_hotkey='F3'} | ConvertTo-Json),$utf)
    }
    $services=Join-Path $dir 'Службы'
    Copy-Item -LiteralPath "$src/KNE.Tests/Compatibility/Fixtures/C" -Destination $services -Recurse
    [IO.File]::WriteAllText("$services/engine/game.json",'{"main_menu":true,"auto_save":true,"rollback_depth":4}')
    Copy-Item "$env:WINDIR/Fonts/arial.ttf" "$services/game/probe.ttf"
    $serviceScript=@'
function main()
    set_text_speed(0)
    create_folder('nested')
    write_text_file('nested/text.txt','a')
    write_text_file('nested/text.txt','b','append')
    read_text_file('nested/text.txt')
    path_exists('nested')
    list_files('nested')
    file_size('nested/text.txt')
    real_time()
    real_date()
    build_version()
    build_info()
    device_info()
    launch_count()
    play_time()
    persistent_set('test',true)
    persistent_get('test')
    persistent_has('test')
    enable_console()
    disable_console()
    global_pause(0.01)
    show_input(true)
    show_fps(true)
    watermark('KNE', 'top_right', 75)
    global_timer('show','HH:mm:ss')
    background('game/bg.png')
    connect_font('game/probe.ttf','Probe')
    save_named('manual')
    d(nil, '{font=Probe}One{/font}')
    take_screenshot('test.png')
    open_browser('https://example.org/')
    global_timer('hide')
    show_fps(false)
    save_list()
    save_exists('manual')
    d(nil, 'Two')
    kne_end('menu','')
end
'@
    [IO.File]::WriteAllText("$services/game/scenes/main.krl",$serviceScript,$utf)
    $restart=Join-Path $dir 'Контроль A-restart'
    Copy-Item -LiteralPath $full -Destination $restart -Recurse
    [IO.File]::WriteAllText("$restart/game/scenes/main.krl", "function main()`n    set_text_speed(0)`n    d(nil, state.order)`n    restart_game()`nend", $utf)
    $scene=Join-Path $dir 'Сцена без специального допуска'
    Copy-Item -LiteralPath "$src/KNE.Tests/Compatibility/Fixtures/C" -Destination $scene -Recurse
    $gameSettings=[IO.File]::ReadAllText("$scene/engine/game.json") | ConvertFrom-Json -AsHashtable
    $gameSettings['debug_enabled']=$true
    $gameSettings['auto_save']=$true
    [IO.File]::WriteAllText("$scene/engine/game.json",($gameSettings | ConvertTo-Json),$utf)
    New-Item "$scene/translations" -ItemType Directory | Out-Null
    $key=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($utf.GetBytes("Dialogue`nИнверсия")))
    [IO.File]::WriteAllText("$scene/translations/en.json",(@{$key='Inversion'} | ConvertTo-Json),$utf)
    $reference="$src/../docs/architecture/phase-6/references/1280"
    Copy-Item "$reference/scene-performance.json" "$scene/engine/"
    Copy-Item "$reference/night.png" "$scene/game/"
    $source=[IO.File]::ReadAllText("$scene/game/scenes/main.krl")
    $tail=@'
    goto_scene('lighthouse')
end
function lighthouse()
    hide_character()
    background('game/night.png')
    d('Мира', 'После перехода')
    kne_end('menu', '')
end
'@
    [IO.File]::WriteAllText("$scene/game/scenes/main.krl", $source.Substring(0,$source.IndexOf('    kne_end'))+$tail,$utf)
}
$changed=Join-Path $dir 'Changed'
Copy-Item -LiteralPath $project -Destination $changed -Recurse
[IO.File]::AppendAllText("$changed/game/scripts/a.lua"," -- changed",$utf)

$graph=Join-Path $dir 'Граф'
New-Item "$graph/game/scenes" -ItemType Directory | Out-Null
Copy-Item "$project/engine" $graph -Recurse
[IO.File]::WriteAllText("$graph/project.json",[IO.File]::ReadAllText("$project/project.json").Replace('main.krl','main.knegraph'),$utf)
[IO.File]::WriteAllText("$graph/game/scenes/main.knegraph",'{"Version":1,"FunctionName":"main","Nodes":[{"Id":"start","Kind":"Start","Next":"line"},{"Id":"line","Kind":"Dialogue","Text":"Граф","Next":"end"},{"Id":"end","Kind":"End","EndAction":"menu"}]}',$utf)
$broken=Join-Path $dir 'Ошибка сценария'
Copy-Item $project $broken -Recurse
[IO.File]::WriteAllText("$broken/game/scenes/main.krl", "function main()`n    goto_scene('missing')`nend", $utf)
$unsafe=Join-Path $dir 'Вне подмножества KRL'
Copy-Item $project $unsafe -Recurse
[IO.File]::WriteAllText("$unsafe/game/scenes/main.krl", "function main()`n    d(nil, tostring(42))`nend", $utf)

function Invoke-Player([string]$name,[string[]]$arguments,[string[]]$commands=@(),[switch]$Reject) {
    $info=[Diagnostics.ProcessStartInfo]::new("$publish/KNE.Player.Native.exe")
    $info.WorkingDirectory=$publish
    $info.UseShellExecute=$false
    $info.CreateNoWindow=$true
    $info.RedirectStandardInput=$true
    $info.RedirectStandardOutput=$true
    $info.RedirectStandardError=$true
    $info.StandardInputEncoding=$utf
    $info.StandardOutputEncoding=$utf
    $info.StandardErrorEncoding=$utf
    foreach ($arg in $arguments) { $info.ArgumentList.Add($arg) }
    $process=[Diagnostics.Process]::Start($info)
    try {
        $sample=$SampleChurn -and $name.EndsWith('-churn')
        if(!$sample){$stdout=$process.StandardOutput.ReadToEndAsync()}
        $stderr=$process.StandardError.ReadToEndAsync()
        foreach ($command in $commands) { $process.StandardInput.WriteLine($command) }
        # The worker must exit on EOF, including when a turn is still pending.
        $process.StandardInput.Close()
        $limit=if($Endurance){190000}else{45000}
        if($sample){
            # Read at the existing 20-image markers without pausing the game.
            # PDH reflects the process shortly after the marker. It is not a
            # per-texture allocation counter. Keep absent instances empty.
            $timer=[Diagnostics.Stopwatch]::StartNew()
            $buffer=[Text.StringBuilder]::new()
            while($timer.ElapsedMilliseconds -lt $limit){
                $next=$process.StandardOutput.ReadLineAsync()
                if(!$next.Wait([Math]::Max(0,[int]($limit-$timer.ElapsedMilliseconds)))){break}
                $line=$next.Result
                if($null -eq $line){break}
                [void]$buffer.AppendLine($line)
                if($line -notmatch '^churn (\d+) images=(\d+) bytes=(\d+) private=(\d+) handles=(\d+)'){continue}
                $video=[GpuMemory]::Read('Dedicated')
                $shared=[GpuMemory]::Read('Shared')
                $process.Refresh()
                $id=$process.Id
                [pscustomobject]@{
                    route=$name; step=[int]$Matches[1]-1; images=$Matches[2]; bytes=$Matches[3]
                    private=$Matches[4]; handles=$Matches[5]
                    working=if(!$process.HasExited){$process.WorkingSet64}
                    dedicated=if($video.ContainsKey($id)){$video[$id]}
                    shared=if($shared.ContainsKey($id)){$shared[$id]}
                }|Export-Csv "$dir/churn.csv" -NoTypeInformation -Append
            }
            $limit=[Math]::Max(0,[int]($limit-$timer.ElapsedMilliseconds))
        }
        if (!$process.WaitForExit($limit)) {
            $process.Kill($true)
            $process.WaitForExit()
            throw "Timeout $name"
        }
        $log=if($sample){$buffer.ToString()}else{$stdout.GetAwaiter().GetResult()}
        $errors=$stderr.GetAwaiter().GetResult()
        [IO.File]::WriteAllText("$dir/$mode-$name.log",$log+$errors,$utf)
        if (($process.ExitCode -ne 0) -ne $Reject.IsPresent) { throw "Unexpected exit $name $errors $log" }
        return @{Id=$process.Id;Text=$log;Errors=$errors;Code=$process.ExitCode}
    } finally {
        if(!$process.HasExited){$process.Kill($true);$process.WaitForExit()}
        $process.Dispose()
    }
}

# These two generated IPC fixtures contain plain files only. Reproduce the
# player's opening inventory before any slots are written, independently of
# the child. Keep a separate stale-revision rejection below.
function New-OpeningRequest([string]$folder,[int]$id=1) {
    [string[]]$entries=foreach($file in Get-ChildItem -LiteralPath $folder -File -Recurse -Force){
        $relative=[IO.Path]::GetRelativePath($folder,$file.FullName).Replace('\','/')
        "$relative $((Get-FileHash -LiteralPath $file.FullName).Hash)`n"
    }
    [Array]::Sort($entries,[StringComparer]::Ordinal)
    $revision=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($utf.GetBytes(($entries -join ''))))
    @{Id=$id;Command='prepare_opening';Text=$revision}|ConvertTo-Json -Compress
}
$prepare=New-OpeningRequest $project
$wrongSequence=New-OpeningRequest $project 2
$graphOpening=New-OpeningRequest $graph
$modes=if($PublishedPlayer){'true'}else{'false','true'}
foreach ($mode in $modes) {
    if($PublishedPlayer){
        $publish=(Resolve-Path -LiteralPath $PublishedPlayer).Path
    }else{
        $publish=Join-Path $dir $mode
        dotnet publish "$src/KNE.Player.Native/KNE.Player.Native.csproj" -c Release -r win-x64 --self-contained $mode -o $publish
        if ($LASTEXITCODE) { throw "Publish failed $mode" }
    }
    $config=Get-Content "$publish/KNE.Player.Native.runtimeconfig.json" -Raw | ConvertFrom-Json -AsHashtable
    $frameworks=@(foreach ($key in 'framework','frameworks','includedFrameworks') {
        foreach ($framework in $config.runtimeOptions[$key]) { $framework.name }
    })
    $deps=Get-Content "$publish/KNE.Player.Native.deps.json" -Raw
    if ($frameworks.Count -ne 1 -or $frameworks[0] -cne 'Microsoft.NETCore.App' -or
        $deps -match 'WindowsDesktop|PresentationFramework|PresentationCore|AvalonEdit|KNE\.Editor\.|System\.Windows\.Forms|UIAutomationProvider|UIAutomationTypes') {
        throw 'Unexpected desktop dependency'
    }

    if ($Gpu) {
        $priorProbe = $env:KNE_NATIVE_SLOT_PROBE
        try {
            $env:KNE_NATIVE_SLOT_PROBE = Join-Path $publish 'KNE.Player.Native.exe'
            dotnet test "$src/KNE.Tests" -c Release --no-build --filter 'FullyQualifiedName~NativeSlotTests'
            if ($LASTEXITCODE) { throw "Slot compatibility failed $mode" }
        } finally { $env:KNE_NATIVE_SLOT_PROBE = $priorProbe }
    }

    $reject=Invoke-Player changed @($changed) -Reject
    if ($reject.Code -ne 3 -or $reject.Text -match 'worker-start' -or $reject.Errors -notmatch '(game/scripts/a\.lua|game/scenes/main\.krl:3)') { throw 'Unexpected project admission' }
    # The first request may contain an editor draft. EOF alone now exits
    # before the worker opens the project, so it cannot prove rejection.
    # A bad source must be rejected before the revision is consumed.
    $reject=Invoke-Player changedWorker @('--worker',$changed) @($prepare) -Reject
    if ($reject.Code -ne 3 -or $reject.Errors -notmatch '(game/scripts/a\.lua|game/scenes/main\.krl:3)') { throw 'Worker did not validate the project' }
    $start='{"Id":2,"Command":"start"}'
    $reject=Invoke-Player expression @($unsafe) -Reject
    if ($reject.Code -ne 3 -or $reject.Text -match 'worker-start' -or $reject.Errors -notmatch 'game/scenes/main\.krl:2') { throw 'Unexpected KRL admission' }
    $reject=Invoke-Player revision @('--worker',$project) @('{"Id":1,"Command":"prepare_opening","Text":"stale"}') -Reject
    if ($reject.Errors -notmatch 'изменился') { throw 'Stale project revision accepted' }
    $check=Invoke-Player graph @('--worker',$graph) @($graphOpening,$start)
    $events=@($check.Text.Trim().Split([char]10) | ConvertFrom-Json)
    if ($events[-1].Snapshot.Story.Text -cne 'Граф') { throw 'Unexpected graph result' }
    $worker=Invoke-Player eof @('--worker',$project) @($prepare,$start)
    $rows=@($worker.Text.Trim().Split([char]10) | ConvertFrom-Json)
    if ($rows.Count -ne 4 -or $rows[3].Id -ne 2 -or $rows[3].Snapshot.Story.Text -cne 'first|second' -or
        $rows[2].Text -ne "worker $($worker.Id) no-desktop") { throw 'Unexpected worker transcript' }
    $bad=Invoke-Player sequence @('--worker',$project) @($wrongSequence) -Reject
    if ($bad.Errors -notmatch 'Invalid Lua command sequence') { throw 'Bad sequence accepted' }
    $bad=Invoke-Player turn @('--worker',$project) @($prepare,$start,'{"Id":3,"Command":"choose","Option":1}') -Reject
    if ($bad.Text -notmatch 'Unexpected command choose in dialogue') { throw 'Wrong turn accepted' }
    "Passed self-contained=$mode admission, IPC, init, EOF and invalid turns"
    if (!$Gpu) { continue }

    # End the request stream at the interactive menu without sending any key.
    # The waiting player must notice worker exit and terminate on its own.
    $lost=Invoke-Player disconnect @($project,'Auto','--verify-disconnect') -Reject
    if ($lost.Errors -notmatch 'Lua-worker stopped while waiting for input' -or
        $lost.Text -notmatch 'worker-start (\d+)') { throw "Missed worker exit $($lost.Errors)" }
    $workerId=[int]$Matches[1]
    if ($lost.Text -notmatch "worker $workerId no-desktop" -or $lost.Text -notmatch "worker-exit $workerId 0" -or
        (Get-Process -Id $workerId -ErrorAction SilentlyContinue)) { throw "Leaked worker $workerId" }
    "Passed self-contained=$mode idle disconnect"
    foreach ($api in 'Vulkan','OpenGL') {
        $result=Invoke-Player "$api-restart" @($restart,$api,'--verify-restart')
        if ([regex]::Matches($result.Text,'worker-exit \d+ 0').Count -ne 2 -or $result.Text -notmatch 'closed 4') { throw 'Failed A-restart' }
        $result=Invoke-Player "$api-scene" @($scene,$api,'--verify-scene')
        if ($result.Text -notmatch 'transition-skip' -or [regex]::Matches($result.Text,'transition-complete').Count -ne 9 -or
            $result.Text -notmatch 'closed 41') { throw 'Failed KRL scene' }
        "Passed restart and KRL scene $mode $api"
        foreach ($kind in 'embedded','window','terminal') {
            $result=Invoke-Player "$api-console-$kind" @("$dir/console-$kind",$api,'--verify-console')
            if ([regex]::Matches($result.Text,'console-pause ').Count -ne 2 -or
                ($kind -eq 'terminal' -and $result.Text -notmatch 'terminal-reply') -or
                ($kind -ne 'terminal' -and [regex]::Matches($result.Text,'console-size ').Count -ne 2)) {
                throw "Console $kind"
            }
        }
        "Passed debug consoles $mode $api"
        foreach ($negative in $invalidData,$corrupt,$invalidSound) {
            $result=Invoke-Player "$api-negative" @($negative,$api,'--verify-error')
            if ($result.Text -notmatch 'scenario-error' -or $result.Text -match 'focused-no') { throw "Invalid service accepted $negative" }
        }
        $result=Invoke-Player "$api-services" @($services,$api,'--verify-services')
        if ($result.Text -notmatch 'services named auto replay') { throw 'Failed system services' }
        $stressFlag=if ($Endurance) {'--verify-endurance'} else {'--verify-churn'}
        $result=Invoke-Player "$api-churn" @($churn,$api,$stressFlag)
        if ([regex]::Matches($result.Text,'churn ').Count -ne ($last+1)/20 -or
            $result.Text -notmatch "closed $($last+3)") { throw 'Resource churn' }
        $result.Text -split "`n" | Where-Object { $_ -match '^churn ' }
        $result=Invoke-Player "$api-media" @($media,$api,'--verify-media')
        if ([regex]::Matches($result.Text,'pcm \w+ 8000 440').Count -ne 2 -or $result.Text -notmatch 'video-ended' -or $result.Text -notmatch 'closed 4') { throw 'Failed media' }
        $result=Invoke-Player "$api-media-close" @($media,$api,'--verify-media-close')
        if ($result.Text -notmatch 'video-close' -or $result.Text -match 'video-ended' -or $result.Text -notmatch 'closed 3') {
            throw 'Movie survived host cancellation'
        }
        $result=Invoke-Player "$api-pages" @($full,$api,'--verify-pages')
        if ($result.Text -notmatch 'page 10 ' -or $result.Text -notmatch 'closed 5') { throw 'Failed game pages' }
        $result=Invoke-Player "$api-error" @($broken,$api,'--verify-error')
        if ($result.Text -notmatch 'scenario-error' -or $result.Text -notmatch 'closed 3') { throw 'Failed error recovery' }
        "Passed media, pages and error recovery $mode $api"
        foreach ($run in '--verify-full','--verify-prompt-close') {
            $result=Invoke-Player "$api$run" @($full,$api,$run)
            $log=$result.Text
            if ($log -notmatch 'worker-start (\d+)') { throw 'No Lua worker' }
            $child=[int]$Matches[1]
            if ($child -eq $result.Id -or $log -notmatch "api $api" -or $log -notmatch "worker-exit $child 0" -or
                $log -notmatch "player $($result.Id) no-desktop" -or $log -notmatch 'permission 1 focused-no' -or
                [regex]::Matches($log,'window \d+x\d+').Count -ne 2 -or
                (Get-Process -Id $child -ErrorAction SilentlyContinue)) { throw "Incomplete Windows check $log" }
            if ($run -eq '--verify-full') {
                if ($log -notmatch 'closed 22' -or $log -notmatch 'permission 2 focused-no' -or
                    [regex]::Matches($log,'preedit').Count -ne 9 -or
                    [regex]::Matches($log,"worker $child no-desktop").Count -ne 22) { throw "Incomplete A-full route $log" }
            } elseif ($log -notmatch 'closed 7' -or $log -match 'turn 7 ') { throw "Late prompt response $log" }
            "Passed self-contained=$mode $api $run player=$($result.Id) worker=$child"
        }
    }
    foreach ($api in 'Vulkan','OpenGL','Auto') {
        foreach ($run in '--verify','--verify-close') {
            $result=Invoke-Player "$api$run" @($project,$api,$run)
            $log=$result.Text
            if ($log -notmatch 'worker-start (\d+)') { throw 'No worker' }
            $child=[int]$Matches[1]
            if ($child -eq $result.Id -or $log -notmatch "worker-exit $child 0" -or
                $log -notmatch "player $($result.Id) no-desktop" -or
                (Get-Process -Id $child -ErrorAction SilentlyContinue)) { throw "Process leak $log" }
            if ($api -ne 'Auto' -and $log -notmatch "api $api") { throw 'Unexpected fallback' }
            if ($run -eq '--verify-close') {
                if ($log -match 'frame ' -or $log -notmatch 'closed 0') { throw 'Late first frame' }
            } elseif ($log -notmatch 'closed 7' -or $log -notmatch 'route 2 menu' -or $log -notmatch 'route 1 menu' -or
                [regex]::Matches($log,"worker $child no-desktop").Count -ne 7) { throw "Incomplete run $log" }
            "Passed self-contained=$mode $api $run player=$($result.Id) worker=$child"
        }
    }
}
if ($Gpu -and (Compare-Object $original (Get-ProjectFiles $full) -CaseSensitive)) { throw 'A-full modified during playback' }
if (Compare-Object $before (Get-ProjectFiles) -CaseSensitive) { throw 'A-min modified during playback' }

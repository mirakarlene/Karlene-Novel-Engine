# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output,
      [ValidateSet('OpenGL','Vulkan')][string]$Api='OpenGL',
      [Parameter(Mandatory)][string]$Player,
      [switch]$Interactive, [switch]$IsolatedChild)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if (!$IsWindows -or [IntPtr]::Size -ne 8) { throw 'Windows x64 is required' }
Add-Type -TypeDefinition ([IO.File]::ReadAllText("$PSScriptRoot/InputDesktop.cs.txt"))
if ($Interactive) { throw "Use only an isolated desktop" }
if (!$IsolatedChild) {
    $Output=(New-Item $Output -ItemType Directory).FullName
    $Player=(Resolve-Path -LiteralPath $Player).Path
    # Keyboard messages on a private desktop lack system keyboard focus.
    # Send scancodes to the player SDL queue without activating the desktop.
    $source=[IO.File]::ReadAllText("$PSScriptRoot/../Kne.EditorProbe/AutomationHost.cs.txt") + "`n" +
        [IO.File]::ReadAllText("$PSScriptRoot/PreviewKeys.cs.txt")
    [IO.File]::WriteAllText("$Output/PreviewKeys.cs",$source)
    dotnet build "$Output/PreviewKeys.cs" -c Release -o "$Output/keys" -p:NuGetAudit=false -p:PublishAot=false
    if ($LASTEXITCODE) {throw 'SDL keyboard probe build failed'}
    $code=[InputDesktop]::Run([Environment]::ProcessPath,$PSCommandPath,$Output,$Api,$Player)
    if (Test-Path "$Output/steps.log") { Get-Content "$Output/steps.log" }
    if ($code) { throw "Desktop probe failed ($code)" }
    return
}
function Step([string]$Message) {
    [IO.File]::AppendAllText("$Output/steps.log","$Message`n")

}


. "$PSScriptRoot/InputActions.ps1"
function Click-Panel([int]$x,[int]$y) {
    $b=[InputDesktop]::Bounds($window)
    $k=[Math]::Min($b[2]/1280,$b[3]/784)
    [InputDesktop]::Click($window,$playerProcess.Id,$false,[int]($b[0]+$b[2]/2+($x-640)*$k),[int]($b[1]+$b[3]/2+($y-392)*$k))
}

$children=[Collections.Generic.List[object]]::new()
function Start-Session([string]$source,[bool]$cancel=$false,[string]$node='',[string]$rootPath=$game){
    $info=[Diagnostics.ProcessStartInfo]::new($Player)
    $info.UseShellExecute=$false
    $info.CreateNoWindow=$true
    $info.RedirectStandardError=$true
    $info.RedirectStandardInput=$true
    $info.RedirectStandardOutput=$true
    $info.StandardInputEncoding=[Text.UTF8Encoding]::new($false)
    $info.StandardOutputEncoding=$info.StandardErrorEncoding=[Text.Encoding]::UTF8
    $info.ArgumentList.Add($(if ($source){'--preview'}else{'--editor'}))
    $info.ArgumentList.Add($rootPath)
    $info.ArgumentList.Add($Api)
    if ($node) {
        $name="kne-preview-$([guid]::NewGuid())"
        $pipe=[IO.Pipes.NamedPipeServerStream]::new($name,'Out',1,'Byte','Asynchronous, CurrentUserOnly')
        $info.Environment['DOTNET_STARTUP_HOOKS']="$Output/keys/PreviewKeys.dll"
        $info.Environment['KNE_PROBE_KEYS']=$name
    }
    $playerProcess=[Diagnostics.Process]::Start($info)
    $errors=$playerProcess.StandardError.ReadToEndAsync()
    $slot=@{process=$playerProcess;errors=$errors;log=$playerProcess.StandardOutput.ReadToEndAsync()}
    $children.Add($slot)
    if ($node) {
        $slot.pipe=$pipe
        if (!$pipe.WaitForConnectionAsync().Wait(10000)) {throw 'SDL key channel timeout'}
        $slot.keys=[IO.StreamWriter]::new($pipe)
        $slot.keys.AutoFlush=$true
    }
    if($source){
        $draft=@{File='game/scenes/main.krl';Source=$source;Line=1;Function='main';Scene=$true;WaitForEditor=$cancel}
        if ($node) {
            $draft.File='game/scenes/chapter.knegraph'
            $draft.Function='chapter'
            $draft.Scene=$node -eq 'scene'
            if (!$draft.Scene) { $draft.NodeId=$node }
        }
        $playerProcess.StandardInput.WriteLine(($draft|ConvertTo-Json -Compress))
    }
    if ($cancel) {
        $playerProcess.StandardInput.Close()
        if(!$playerProcess.WaitForExit(10000)){throw "Early close timed out"}
        if($playerProcess.ExitCode){throw "Early close: $($errors.Result)"}
        return
    }
    $slot.window=Wait-Until 'window' {
        $h=[InputDesktop]::Find($playerProcess.Id)
        if ($h -ne [IntPtr]::Zero){$h}
    }
}
function In-Session([int]$index,[scriptblock]$action){
    $slot=$children[$index]
    $playerProcess=$slot.process
    $window=$slot.window
    $errors=$slot.errors
    [InputDesktop]::Guard($window,$playerProcess.Id,$false)
    & $action
}

try {
    $null=[InputDesktop]::SetThreadDpiAwarenessContext(-4)
    Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
    $game="$Output/project"
    Copy-Item -LiteralPath "$PSScriptRoot/../../KNE.Tests/Compatibility/Fixtures/C" -Destination $game -Recurse
    $original=[IO.File]::ReadAllText("$game/game/scenes/main.krl")
    $draft=@'
function main()
    set_text_speed(0)
    text_input('{"variable":"friend","prompt":"Имя","placeholder":"Введите имя","auto_focus":true}')
    d('Мира', 'Привет, {friend}!')
    kne_choice('{"prompt":"Продолжить?","options":[{"text":"Сейчас"},{"text":"Позже"}],"timer":{"seconds":3,"default_option":2,"timer_display":"bar"}}')
    d('Мира', 'Таймер завершён')
    kne_end('menu','')
end
'@
    Start-Session $draft
    Start-Session $original
    In-Session 0 {
        (Control field).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('Лира')
    }
    In-Session 1 {
        [InputDesktop]::Minimum($window)
        $null=Control speaker 'Мира'
        Click-Panel 1120 750
        $null=Control body 'Инверсия'
    }
    Start-Session $draft $true
    In-Session 0 {
        if((Control field).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value -cne 'Лира'){throw 'Lost input'}
        Click-Control submit
        $null=Control body 'Привет, Лира!'
        Click-Panel 1120 750
        $null=Control answer-2 'Позже'
        $null=Control body 'Таймер завершён'
    }
    In-Session 1 {
        # Кнопки возврата появляются только после последней реплики.
        Click-Panel 1120 750
        Click-Control back
        $null=Control body 'Инверсия'
        Click-Panel 1120 750
        Click-Control restart
        $null=Control speaker 'Мира'
    }
    if(Test-Path "$game/saves"){throw 'Preview persisted state'}
    Start-Session ''
    In-Session 3 {Click-Control start; $null=Control speaker 'Мира'}
    In-Session 0 {$null=Control body 'Таймер завершён'}
    if([IO.File]::ReadAllText("$game/game/scenes/main.krl") -cne $original){throw 'Draft leaked'}
    # Use the same on-disk graph for both routes, but deliver an unsaved
    # trigger graph as the draft. The other windows must keep their state.
    $chapter=[IO.File]::ReadAllText("$PSScriptRoot/../../KNE.Tests/Compatibility/Fixtures/B/game/scenes/chapter.knegraph")
    $file="$game/game/scenes/chapter.knegraph"
    [IO.File]::WriteAllText($file,$chapter)
    $events=@'
{"Version":1,"FunctionName":"chapter","Nodes":[
  {"Id":"start","Kind":"Start","Next":"speed"},
  {"Id":"speed","Kind":"SetDialogueSpeed","Amount":0,"Next":"chord"},
  {"Id":"chord","Kind":"TriggerCombination","Trigger":{"Kind":"key","Keys":"Ctrl+E"},"Next":"line"},
  {"Id":"line","Kind":"Dialogue","Text":"Сочетание принято","Next":"escape"},
  {"Id":"escape","Kind":"TriggerKey","Trigger":{"Kind":"key","Keys":"Escape"},"Next":"zone"},
  {"Id":"zone","Kind":"TriggerHotspot","Trigger":{"Kind":"hotspot","X":100,"Y":100,"Width":200,"Height":200},"Next":"hold"},
  {"Id":"hold","Kind":"TriggerLongPress","Trigger":{"Kind":"long_press","Keys":"A","HoldSeconds":0.2},"Next":"after"},
  {"Id":"after","Kind":"Dialogue","Text":"Зона принята","Next":"end"},
  {"Id":"end","Kind":"End"}
]}
'@
    function Assert-Waiting {
        $condition=[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty,'body')
        [InputDesktop]::Guard($window,$playerProcess.Id,$false)
        $root=[Windows.Automation.AutomationElement]::FromHandle($window)
        if ($root.FindFirst([Windows.Automation.TreeScope]::Children,$condition)) { throw 'Passed trigger without matching input' }
    }
    function Press-Chord {
        $slot.keys.WriteLine("down 224 64`ndown 8 64`nup 8 64`nup 224")
    }
    Start-Session $events $false 'scene'
    In-Session 4 {
        $slot.keys.WriteLine("down 8`nup 8")
        Start-Sleep -Milliseconds 180
        Assert-Waiting
        Press-Chord
        $null=Control body 'Сочетание принято'
        Click-Panel 1120 750
        Start-Sleep -Milliseconds 250
        $slot.keys.WriteLine("down 41`nup 41")
        Start-Sleep -Milliseconds 250
        Click-Panel 180 170
        Start-Sleep -Milliseconds 250
        $slot.keys.WriteLine("down 4")
        $null=Control body 'Зона принята'
        $slot.keys.WriteLine("up 4")
        Click-Panel 1120 750
        Click-Control back
        $null=Control body 'Зона принята'
    }
    Start-Session $events $false 'line'
    In-Session 5 {
        Start-Sleep -Milliseconds 200
        Assert-Waiting
        Press-Chord
        $null=Control body 'Сочетание принято'
    }
    In-Session 4 { $null=Control body 'Зона принята' }
    if([IO.File]::ReadAllText($file) -cne $chapter){throw 'Trigger draft leaked'}
    Step "R04 $Api scene, Escape, hotspot, hold, replay, frame seek passed"
    # A separate, saved project exercises the regular launch path. Use real
    # mouse clicks with no startup hook. Returning from a one-shot handler
    # must restore the same line and leave the next click to the game.
    $regular="$Output/events"
    Copy-Item -LiteralPath "$PSScriptRoot/../../KNE.Tests/Compatibility/Fixtures/C" -Destination $regular -Recurse
    $config="$regular/project.json"
    [IO.File]::WriteAllText($config,[IO.File]::ReadAllText($config).Replace('main.krl','main.knegraph'))
    [IO.File]::WriteAllText("$regular/game/scenes/main.krl",$original.Replace('function main()','function alternate()'))
    [IO.File]::WriteAllText("$regular/game/scenes/main.knegraph",@'
{"Version":1,"FunctionName":"main","Nodes":[
  {"Id":"start","Kind":"Start","Next":"speed"},
  {"Id":"speed","Kind":"SetDialogueSpeed","Amount":0,"Next":"line"},
  {"Id":"line","Kind":"Dialogue","Text":"Основной поток","Next":"hide"},
  {"Id":"button","Kind":"TriggerButton","Trigger":{"Kind":"button","Button":"next","Once":true},"Next":"event"},
  {"Id":"event","Kind":"Dialogue","Text":"Ответ на событие","Next":"return"},
  {"Id":"return","Kind":"End","EndAction":"Return"},
  {"Id":"hide","Kind":"TriggerTextClosed","Trigger":{"Kind":"text_closed"},"Next":"after"},
  {"Id":"after","Kind":"Dialogue","Text":"Текст закрыт","Next":"end"},
  {"Id":"end","Kind":"End"}
]}
'@)
    Start-Session '' $false '' $regular
    In-Session 6 {
        Click-Control start
        foreach ($label in 'Основной поток','Ответ на событие','Основной поток') {
            $null=Control body $label
            Click-Control body
        }
        $null=Control body 'Текст закрыт'
    }
    Step "R04 $Api regular game, one-shot button and panel close passed"
    foreach($slot in $children){
        if (!$slot.process.HasExited){$slot.process.StandardInput.Close()}
        if (!$slot.process.WaitForExit(8000)){throw "Player shutdown timed out"}
        if ($slot.process.ExitCode){throw "Exit $($slot.errors.Result)"}
        # A restart replaces the worker. Compare the full set of starts
        # and clean exits for each player, including the cancelled one.
        $log=$slot.log.Result
        $starts=@([regex]::Matches($log,'(?m)^worker-start (\d+)') | ForEach-Object {$_.Groups[1].Value})
        $ends=@([regex]::Matches($log,'(?m)^worker-exit (\d+) 0\r?$') | ForEach-Object {$_.Groups[1].Value})
        $expected=if ($slot.process.Id -eq $children[1].process.Id){2}else{1}
        if ($starts.Count -ne $expected -or (Compare-Object $starts $ends)){throw "Workers: $log"}
    }
    Step "R04 $Api two simultaneous previews, early cancel, timer, back, restart and separate game passed"

    [IO.File]::WriteAllText($file,$events.Replace('"TriggerCombination"','"TriggerButton"').Replace('"Kind":"key","Keys":"Ctrl+E"','"Kind":"button","Button":"screen:unknown/save"'))
    $reason=(& $Player --inspect $game 2>&1 | Out-String)
    if($LASTEXITCODE -ne 3 -or $reason -notmatch 'screen:unknown/save' -or $reason -notmatch 'chord' -or $reason -notmatch 'chapter.knegraph'){
        throw "Expected a specific button rejection, received $LASTEXITCODE $reason"
    }
    Step "R04 unsupported screen button rejected by file, node and id (exit 3)"
} catch {
    Step "$_ $($_.ScriptStackTrace)"
    throw
} finally {
    foreach ($slot in $children){
        if(!$slot.process.HasExited){$slot.process.Kill($true);$slot.process.WaitForExit()}
        Step $slot.log.Result
        Step $slot.errors.Result
        if ($slot.ContainsKey('pipe')) { $slot.pipe.Dispose() }
        $slot.process.Dispose()
    }
}

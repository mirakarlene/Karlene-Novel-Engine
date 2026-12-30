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
function Start-Session([string]$source,[bool]$cancel=$false){
    $info=[Diagnostics.ProcessStartInfo]::new($Player)
    $info.UseShellExecute=$false
    $info.CreateNoWindow=$true
    $info.RedirectStandardError=$true
    $info.RedirectStandardInput=$true
    $info.RedirectStandardOutput=$true
    $info.StandardInputEncoding=[Text.UTF8Encoding]::new($false)
    $info.StandardOutputEncoding=$info.StandardErrorEncoding=[Text.Encoding]::UTF8
    $info.ArgumentList.Add($(if ($source){'--preview'}else{'--editor'}))
    $info.ArgumentList.Add($game)
    $info.ArgumentList.Add($Api)
    $playerProcess=[Diagnostics.Process]::Start($info)
    $errors=$playerProcess.StandardError.ReadToEndAsync()
    $slot=@{process=$playerProcess;errors=$errors;log=$playerProcess.StandardOutput.ReadToEndAsync()}
    $children.Add($slot)
    if($source){
        $draft=@{File='game/scenes/main.krl';Source=$source;Line=1;Function='main';Scene=$true;WaitForEditor=$cancel}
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

    # The standalone player does not yet execute trigger nodes. Check the
    # explicit rejection separately from the supported live preview route.
    $chapter=[IO.File]::ReadAllText("$PSScriptRoot/../../KNE.Tests/Compatibility/Fixtures/B/game/scenes/chapter.knegraph")
    [IO.File]::WriteAllText("$game/game/scenes/chapter.knegraph",$chapter.Replace('"Dialogue"','"TriggerCombination"'))
    $reason=(& $Player --inspect $game 2>&1 | Out-String)
    if($LASTEXITCODE -ne 3 -or $reason -notmatch 'TriggerCombination' -or $reason -notmatch 'chapter.knegraph'){
        throw "Expected a specific trigger rejection, received $LASTEXITCODE $reason"
    }
    Step "R04 TriggerCombination rejected by admission (exit 3)"
} catch {
    Step "$_ $($_.ScriptStackTrace)"
    throw
} finally {
    foreach ($slot in $children){
        if(!$slot.process.HasExited){$slot.process.Kill($true);$slot.process.WaitForExit()}
        Step $slot.log.Result
        Step $slot.errors.Result
        $slot.process.Dispose()
    }
}

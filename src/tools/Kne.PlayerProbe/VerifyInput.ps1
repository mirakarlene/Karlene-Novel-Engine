# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output,
      [ValidateSet('OpenGL','Vulkan')][string]$Api='OpenGL',
      [string]$Player="$PSScriptRoot/../../KNE.Player.Native/bin/Release/net11.0/KNE.Player.Native.exe",
      [switch]$Interactive, [switch]$IsolatedChild)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if (!$IsWindows -or [IntPtr]::Size -ne 8) { throw 'Windows x64 is required' }
Add-Type -TypeDefinition ([IO.File]::ReadAllText("$PSScriptRoot/InputDesktop.cs.txt"))
if (!$IsolatedChild) {
    $Output=(New-Item $Output -ItemType Directory).FullName
    $Player=(Resolve-Path -LiteralPath $Player).Path
    if (!$Interactive) {
        $code=[InputDesktop]::Run([Environment]::ProcessPath,$PSCommandPath,$Output,$Api,$Player)
        if (Test-Path "$Output/steps.log") { Get-Content "$Output/steps.log" }
        if ($code) { throw "Desktop probe failed ($code)" }
        return
    }
} elseif ($Interactive) { throw 'Interactive mode cannot run on an isolated desktop' }
function Step([string]$Message) {
    [IO.File]::AppendAllText("$Output/steps.log","$Message`n")
    if ($Interactive) { Write-Host $Message }
}

function New-InputProject {
    $game="$Output/project"
    Copy-Item -LiteralPath "$PSScriptRoot/../../KNE.Tests/Compatibility/Fixtures/C" -Destination $game -Recurse
    # The fixture has no external calls, audio or access to the clipboard.
    $script=@'
function main()
    set_text_speed(0)
    kne_choice('{"prompt":"Маршрут","options":[{"text":"Первый"},{"text":"Второй"}]}')
    text_input('{"variable":"friend","prompt":"Имя","placeholder":"Введите имя","auto_focus":true}')
    d('Мира', 'Привет, {friend}!')
    kne_end('menu','')
end
'@
    $layout=@'
{"version":1,"screens":[
  {"id":"home","kind":"main_menu","name":"Начало","elements":[
    {"id":"start","action":"start","text":"Начать","x":460,"y":240,"width":360,"height":60},
    {"id":"about","action":"navigate","target":"details","text":"Об этом проекте","x":460,"y":330,"width":360,"height":60},
    {"id":"exit","action":"exit","text":"Выход","x":460,"y":420,"width":360,"height":60}]},
  {"id":"details","kind":"custom","name":"Сведения","elements":[
    {"id":"caption","type":"text","text":"Контрольный проект","x":150,"y":150,"width":400,"height":60},
    {"id":"wide","action":"fullscreen","text":"Полный экран","x":760,"y":400,"width":260,"height":60},
    {"id":"return","action":"back","text":"Назад","x":760,"y":500,"width":260,"height":60}]}
]}
'@
    [IO.File]::WriteAllText("$game/game/scenes/main.krl",$script)
    [IO.File]::WriteAllText("$game/engine/screens.json",$layout)
    New-Item "$game/translations","$game/saves" -ItemType Directory | Out-Null
    $key=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes("Dialogue`nПривет, {friend}!")))
    [IO.File]::WriteAllText("$game/translations/en.json",(@{$key='Hello, {friend}!'} | ConvertTo-Json))
    [IO.File]::WriteAllText("$game/saves/preferences.json",'{"Language":"en"}')
    return $game
}

# Poll UIA on each new frame. Never keep a provider across a page transition.
function Wait-Until([string]$name,[scriptblock]$test) {
    $clock=[Diagnostics.Stopwatch]::StartNew()
    do {
        if ($playerProcess.HasExited) { throw "Exit before $name $($errors.Result)" }
        try {
            $result=& $test
            if ($result) { Step "ok $name"; return $result }
        } catch [Windows.Automation.ElementNotAvailableException] { }
        Start-Sleep -Milliseconds 35
    } while ($clock.Elapsed.TotalSeconds -lt 10)
    if ($name -ne 'window') {
        [InputDesktop]::Guard($window,$playerProcess.Id,$Interactive)
        $root=[Windows.Automation.AutomationElement]::FromHandle($window)
        Step "Window $($root.Current.Name) bounds $([InputDesktop]::Bounds($window))"
        foreach($child in $root.FindAll([Windows.Automation.TreeScope]::Children,[Windows.Automation.Condition]::TrueCondition)) {
            Step "id=$($child.Current.AutomationId) name=$($child.Current.Name) focus=$($child.Current.HasKeyboardFocus) area=$($child.Current.BoundingRectangle)"
        }
    }
    throw "Timeout $name"
}
function Control([string]$id,[string]$label='',[switch]$Focus) {
    $condition=[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty,$id)
    Wait-Until "$id $label" {
        [InputDesktop]::Guard($window,$playerProcess.Id,$Interactive)
        $root=[Windows.Automation.AutomationElement]::FromHandle($window)
        $item=$root.FindFirst([Windows.Automation.TreeScope]::Children,$condition)
        if ($item -and $item.Current.IsEnabled -and (!$Focus -or $item.Current.HasKeyboardFocus) -and
            (!$label -or $item.Current.Name -ceq $label) -and !$item.Current.BoundingRectangle.IsEmpty) {
            return $item
        }
    }
}
function Click-Control([string]$id) {
    $box=(Control $id).Current.BoundingRectangle
    [InputDesktop]::Click($window,$playerProcess.Id,$Interactive,[int]($box.X+$box.Width/2),[int]($box.Y+$box.Height/2))
}
function Press-Key([int]$key,[bool]$alt=$false) {
    if (!$Interactive) { throw 'Keyboard injection requires explicit -Interactive' }
    [InputDesktop]::Key($window,$playerProcess.Id,$key,$alt)
}
function Test-Route([int]$option) {
    $null=Control start 'Начать'
    Click-Control about
    $null=Control caption 'Контрольный проект'
    Click-Control return
    $null=Control start -Focus
    if ($Interactive) { Press-Key 13 }
    else { (Control start).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() }
    $null=Control answer-1 'Первый'
    $null=Control answer-2 'Второй'
    Click-Control "answer-$option"
    $null=Control field -Focus
    if ($Interactive) { [InputDesktop]::Text($window,$playerProcess.Id,'Лира') }
    else { (Control field).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('Лира') }
    $null=Wait-Until 'Unicode' {
        $field=Control field
        $field.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value -ceq 'Лира'
    }
    Click-Control submit
    $null=Control body 'Hello, Лира!'
    if ($Interactive) { Press-Key 13 } else { Click-Control body }
    $null=Control start
}
$previousDpi=[IntPtr]::Zero
try {
    Step "$Api interactive=$Interactive"
    $previousDpi=[InputDesktop]::SetThreadDpiAwarenessContext(-4)
    Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
    $game=New-InputProject
    foreach ($motion in $false,$true) {
        if ($motion) {
            # Use the same single change as the phase 5 WPF recording.
            $game="$Output/motion"
            Copy-Item -LiteralPath "$PSScriptRoot/../../KNE.Tests/Compatibility/Fixtures/C" -Destination $game -Recurse
            $shader="$game/game/negative.kneshader"
            [IO.File]::WriteAllText($shader,[IO.File]::ReadAllText($shader).Replace('ShaderInvert','ShaderScanlines'))
        }
        $info=[Diagnostics.ProcessStartInfo]::new($Player)
        $info.UseShellExecute=$false
        $info.CreateNoWindow=$true
        $info.RedirectStandardError=$true
        $info.ArgumentList.Add($game)
        $info.ArgumentList.Add($Api)
        $playerProcess=[Diagnostics.Process]::Start($info)
        try {
            $errors=$playerProcess.StandardError.ReadToEndAsync()
            $window=Wait-Until 'window' {
                $h=[InputDesktop]::Find($playerProcess.Id)
                if ($h -ne 0) { $h }
            }
            # Negative controls check the guard without synthesizing input.
            $rejected=$false
            try { [InputDesktop]::Guard($window,$PID,$false) }
            catch [InvalidOperationException] { $rejected=$true }
            if (!$rejected) { throw 'Accepted a foreign window' }
            $null=Control start
            if ($motion) {
                Click-Control start
                $null=Control speaker 'Мира'
                Click-Control body
                $null=Control body 'Инверсия'
                # Allow the live renderer to animate before leaving the effect.
                Start-Sleep -Milliseconds 350
                Click-Control body
                $null=Control start
            } else {
                $initial=[InputDesktop]::Bounds($window) -join ','
                Step "client $initial"
                if (!$Interactive) {
                    Click-Control about
                    $null=Control wide
                    (Control wide).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
                    $null=Wait-Until 'fullscreen' { [InputDesktop]::Fullscreen($window) }
                    (Control wide).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
                    $null=Wait-Until 'restore' { ([InputDesktop]::Bounds($window) -join ',') -eq $initial }
                    Click-Control return
                } else {
                    Press-Key 122
                    $null=Wait-Until 'fullscreen' { [InputDesktop]::Fullscreen($window) }
                    Press-Key 13 $true
                    $null=Wait-Until 'restore' { ([InputDesktop]::Bounds($window) -join ',') -eq $initial }
                }
                Test-Route 1
                [InputDesktop]::Guard($window,$playerProcess.Id,$Interactive)
                [InputDesktop]::Minimum($window)
                $dpi=[InputDesktop]::GetDpiForWindow($window)/96.0
                $null=Wait-Until '640x480 DIP' {
                    $b=[InputDesktop]::Bounds($window)
                    $b[2] -eq [Math]::Round(640*$dpi) -and $b[3] -eq [Math]::Round(480*$dpi)
                }
                Test-Route 2
            }
            Click-Control exit
            if (!$playerProcess.WaitForExit(6000) -or $playerProcess.ExitCode) { throw 'Unclean exit' }
            Step "passed motion=$motion"
        } finally {
            if (!$playerProcess.HasExited) { $playerProcess.Kill($true); $playerProcess.WaitForExit() }
            $playerProcess.Dispose()
        }
    }
} catch {
    Step "$_ $($_.ScriptStackTrace)"
    throw
} finally {
    if ($previousDpi -ne 0) { $null=[InputDesktop]::SetThreadDpiAwarenessContext($previousDpi) }
}

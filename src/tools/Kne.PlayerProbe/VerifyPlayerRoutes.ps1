# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output,
      [ValidateSet('OpenGL','Vulkan')][string]$Api='OpenGL',
      [string]$Player="$PSScriptRoot/../../KNE/bin/Release/net11.0-windows/NativePlayer/KNE.Player.Native.exe",
      [switch]$Interactive, [switch]$IsolatedChild)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if (!$IsWindows -or [IntPtr]::Size -ne 8) { throw 'Windows x64 is required' }
Add-Type -TypeDefinition ([IO.File]::ReadAllText("$PSScriptRoot/InputDesktop.cs.txt"))
if ($Interactive) { throw "Use only an isolated desktop" }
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


. "$PSScriptRoot/InputActions.ps1"
function Click-Panel([int]$x,[int]$y) {
    $b=[InputDesktop]::Bounds($window)
    $k=[Math]::Min($b[2]/1280,$b[3]/784)
    [InputDesktop]::Click($window,$playerProcess.Id,$false,[int]($b[0]+$b[2]/2+($x-640)*$k),[int]($b[1]+$b[3]/2+($y-392)*$k))
}
try {
    $null=[InputDesktop]::SetThreadDpiAwarenessContext(-4)
    Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
    $env:KNE_PLAYER_API=$Api
    $game="$Output/project"
    Copy-Item -LiteralPath "$PSScriptRoot/../../KNE.Tests/Compatibility/Fixtures/C" -Destination $game -Recurse
    $scriptFile="$game/game/scenes/main.krl"
    $original=[IO.File]::ReadAllText($scriptFile)
    $routes=if ([IO.Path]::GetFileName($Player) -eq 'KNE.Player.Native.exe') { 'frame','graph','scene','editor','large-cancel','large-frame','large-scene' } else { 'export' }
    foreach ($route in $routes) {
        Step "$route $Api"
        $large=$route -like 'large-*'
        if($large){
            $game="$Output/$route"
            Copy-Item -LiteralPath "$PSScriptRoot/../../KNE.Tests/Compatibility/Fixtures/D" -Destination $game -Recurse
            $scriptFile="$game/game/scenes/main.knegraph"
            $original=[IO.File]::ReadAllText($scriptFile)
        }
        $info=[Diagnostics.ProcessStartInfo]::new($Player)
        $info.UseShellExecute=$false
        $info.CreateNoWindow=$true
        $info.RedirectStandardError=$true
        $info.RedirectStandardInput=$true
        $info.RedirectStandardOutput=$true
        $info.StandardOutputEncoding=[Text.Encoding]::UTF8
        $info.StandardErrorEncoding=[Text.Encoding]::UTF8
        $info.StandardInputEncoding=[Text.UTF8Encoding]::new($false)
        if ($route -ne 'export') {
            $info.ArgumentList.Add($(if ($route -eq 'editor') { '--editor' } else { '--preview' }))
            $info.ArgumentList.Add($game)
            $info.ArgumentList.Add($Api)
        }
        $playerProcess=[Diagnostics.Process]::Start($info)
        try {
            $errors=$playerProcess.StandardError.ReadToEndAsync()
            $log=$null
            $prefix=''
            if ($large) {
                $draft=@{File='game/scenes/main.knegraph';Source=$original.Replace('Строка 101','Проверка 101')
                    Line=1;NodeId='line101';Function='main';Scene=$route -eq 'large-scene';WaitForEditor=$true}
                $playerProcess.StandardInput.WriteLine(($draft | ConvertTo-Json -Compress))
            } elseif ($route -in 'frame','scene','graph') {
                $draft=@{File='game/scenes/main.krl';Source=$original.Replace('Инверсия','Черновик');Line=7;Function='main';Scene=$route -eq 'scene'}
                if ($route -eq 'graph') {
                    $graph=[IO.File]::ReadAllText("$PSScriptRoot/../../KNE.Tests/Compatibility/Fixtures/B/game/scenes/chapter.knegraph")
                    [IO.File]::WriteAllText("$game/game/scenes/chapter.knegraph",$graph)
                    $draft=@{File='game/scenes/chapter.knegraph';Source=$graph.Replace('Граф','Черновик');Line=1;NodeId='line';Function='chapter';Scene=$false}
                }
                $playerProcess.StandardInput.WriteLine(($draft | ConvertTo-Json -Compress))
            }
            if ($large) {
                # Stop at the same boundary as the editor. A superseded
                # request must exit without ever exposing its rendered frame.
                $timeout=[Threading.CancellationTokenSource]::new(15000)
                try {
                    do {
                        $line=$playerProcess.StandardOutput.ReadLineAsync($timeout.Token).AsTask().GetAwaiter().GetResult()
                        if($null -eq $line){throw "No first frame $($errors.Result)"}
                        $prefix+=$line+"`n"
                    } until($line.StartsWith('ready '))
                } finally { $timeout.Dispose() }
                if([InputDesktop]::Find($playerProcess.Id) -ne 0){throw 'Premature preview'}
            }
            $log=$playerProcess.StandardOutput.ReadToEndAsync()
            if($route -eq 'large-cancel'){
                $playerProcess.StandardInput.Close()
                if(!$playerProcess.WaitForExit(7000) -or $playerProcess.ExitCode -or (Test-Path "$game/saves") -or
                    $original -cne [IO.File]::ReadAllText($scriptFile)){throw 'Cancelled preview'}
                Step "passed $route"
                continue
            }
            if($large){$playerProcess.StandardInput.WriteLine('show')}
            $window=Wait-Until 'window' {
                $h=[InputDesktop]::Find($playerProcess.Id)
                if ($h -ne 0) { $h }
            }
            if ($route -in 'editor','export') { Click-Control start }
            # Both modes need a player's answer before line101. The frame
            # search must never choose the branch on the player's behalf.
            if ($large) {
                $null=Control answer-2 'Середина'
                Click-Control answer-2
            } elseif (!$large -and $route -notin 'frame','graph') {
                $null=Control speaker 'Мира'
                if ($route -eq 'scene') { Click-Panel 1120 750 } else { Click-Control body }
            }
            $label=if ($large){'Проверка 101'} elseif ($route -in 'frame','scene','graph') { 'Черновик' } else { 'Инверсия' }
            $null=Control body $label
            $null=Wait-Until 'minimum' {
                [InputDesktop]::Minimum($window)
                $b=[InputDesktop]::Bounds($window)
                $b[2] -eq [Math]::Round(640*[InputDesktop]::GetDpiForWindow($window)/96.0)
            }
            $null=Control body $label
            if ($route -eq 'scene') {
                Click-Panel 1120 750
                Click-Control back
                $null=Control body 'Черновик'
                Click-Panel 1120 750
                Click-Control restart
                $null=Control speaker 'Мира'
            }
            if ($route -eq 'export') { Click-Control body; Click-Control exit }
            else { $playerProcess.StandardInput.Close() }
            if (!$playerProcess.WaitForExit(7000) -or $playerProcess.ExitCode) { throw "Exit $($errors.Result)" }
            if (($prefix+$log.Result) -notmatch 'worker \d+ no-desktop' -or ($prefix+$log.Result) -notmatch 'player \d+ no-desktop') { throw "Module check failed $($log.Result)" }
            if (($large -or $route -in 'frame','scene','graph') -and ((Test-Path "$game/saves") -or $original -cne [IO.File]::ReadAllText($scriptFile))) { throw 'Preview changed project' }
            Step "passed $route"
        } finally {
            if (!$playerProcess.HasExited) { $playerProcess.Kill($true); $playerProcess.WaitForExit() }
            Step $prefix
            if ($log){Step $log.Result}
            Step $errors.Result
            $playerProcess.Dispose()
        }
    }
} catch {
    Step "$_ $($_.ScriptStackTrace)"
    throw
}

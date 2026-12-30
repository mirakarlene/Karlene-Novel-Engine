# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output,
      [ValidateSet('OpenGL','Vulkan')][string]$Api='OpenGL',
      [string]$Player="$PSScriptRoot/../../KNE.Player.Native/bin/Release/net11.0/KNE.Player.Native.exe",
      [switch]$IsolatedChild)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if (!$IsWindows -or [IntPtr]::Size -ne 8) { throw 'Windows x64 is required' }
Add-Type -TypeDefinition ([IO.File]::ReadAllText("$PSScriptRoot/InputDesktop.cs.txt"))
if (!$IsolatedChild) {
    $Output=(New-Item $Output -ItemType Directory).FullName
    $Player=(Resolve-Path -LiteralPath $Player).Path
    $code=[InputDesktop]::Run([Environment]::ProcessPath,$PSCommandPath,$Output,$Api,$Player)
    if (Test-Path "$Output/steps.log") { Get-Content "$Output/steps.log" }
    if ($code) { throw "Desktop probe failed ($code)" }
    return
}
$Interactive=$false
function Step([string]$Message) {
    [IO.File]::AppendAllText("$Output/steps.log","$Message`n")
    if ($Interactive) { Write-Host $Message }
}

. "$PSScriptRoot/InputActions.ps1"
# Only the two Lua samples from this tree are part of the editor launch.
# Never write a player's grant or synthesize global keyboard/mouse input.
function Sample-Revision([string]$id) {
    $manifest=[IO.Path]::Combine($game,'plugins',"$id.kneplugin.json")
    $source=[IO.Path]::Combine($game,'plugins',"$id.lua")
    $inputs=[string[]]@($manifest,$source,(Get-FileHash $manifest).Hash,(Get-FileHash $source).Hash)
    $bytes=[Text.Json.JsonSerializer]::SerializeToUtf8Bytes($inputs,[string[]])
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
}
$previousDpi=[IntPtr]::Zero
try {
    $previousDpi=[InputDesktop]::SetThreadDpiAwarenessContext(-4)
    Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
    $game=[IO.Path]::Combine($Output,'project')
    Copy-Item -LiteralPath "$PSScriptRoot/../../examples/plugins/game" -Destination $game -Recurse
    foreach($route in 'deny','again','editor','preview','trust','trust-again') {
        Step "$Api $route"
        # Probe trust separately. Neither run authorizes execution of C#.
        if ($route -eq 'trust') {
            Copy-Item -Path "$PSScriptRoot/../../examples/plugins/component/*" -Destination "$game/plugins"
        }
        $info=[Diagnostics.ProcessStartInfo]::new($Player)
        $info.UseShellExecute=$false
        $info.CreateNoWindow=$true
        $info.RedirectStandardError=$true
        $info.RedirectStandardInput=$true
        $info.StandardInputEncoding=[Text.UTF8Encoding]::new($false)
        $info.StandardErrorEncoding=[Text.UTF8Encoding]::new($false)
        if ($route -in 'editor','preview') {
            $info.ArgumentList.Add("--$route")
            $info.Environment['KNE_EDITOR_EXTENSIONS']=ConvertTo-Json -Compress -InputObject @(
                @{form=Sample-Revision form},@{logic=Sample-Revision logic})
        }
        $info.ArgumentList.Add($game)
        $info.ArgumentList.Add($Api)
        $playerProcess=[Diagnostics.Process]::Start($info)
        try {
            $errors=$playerProcess.StandardError.ReadToEndAsync()
            if ($route -eq 'preview') {
                $playerProcess.StandardInput.WriteLine((ConvertTo-Json -Compress -InputObject @{
                    File='game/scenes/main.krl'; Line=1; Scene=$true; Function='main'
                    Source="function main()`n set_text_speed(0)`n kne_show_extension('profile')`n d(nil,'Done')`nend"
                }))
            }
            $window=Wait-Until 'window' {
                $h=[InputDesktop]::Find($playerProcess.Id)
                if ($h -ne 0) { $h }
            }
            if ($route -in 'deny','again','trust','trust-again') {
                $null=Control no 'Отклонить'
                $title=if ($route.StartsWith('trust')) {'Доверять игре?'} else {'Права расширения'}
                $allow=if ($route.StartsWith('trust')) {'Доверять'} else {'Разрешить'}
                # Paths on a build agent can span several pages. Navigate
                # only through identified intermediate pages, never accept.
                $current=(Control title).Current.Name
                if ($current -match ('^'+[regex]::Escape($title)+' · 1/([0-9]+)$')) {
                    $pages=[int]$Matches[1]
                    for ($i=1;$i -lt $pages;$i++) {
                        $null=Control title "$title · $i/$pages"
                        (Control yes 'Далее').GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
                        $null=Control title "$title · $($i+1)/$pages"
                    }
                } elseif ($current -ne $title) {throw "Unexpected title $current"}
                $null=Control yes $allow
                Click-Control no
                if (!$playerProcess.WaitForExit(6000) -or $playerProcess.ExitCode) {
                    throw "Unexpected denial $($errors.Result)"
                }
                continue
            }
            if ($route -eq 'editor') {
                Click-Control start
                $null=Control body 'Ready'
                Click-Control body
            }
            $null=Control title 'Профиль игрока'
            if ($route -eq 'preview') {
                [InputDesktop]::Minimum($window)
                Start-Sleep -Milliseconds 300
            }
            (Control 'field/name').GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('Лира')
            $null=Wait-Until 'value' {
                (Control 'field/name').GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value -ceq 'Лира'
            }
            Click-Control 'field/save'
            $null=Control 'field/status' 'Имя сохранено'
            Click-Control back
            $null=Control body 'Done'
            $playerProcess.StandardInput.WriteLine('close')
            if (!$playerProcess.WaitForExit(6000) -or $playerProcess.ExitCode) { throw "Unclean exit $($errors.Result)" }
            Step 'passed'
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

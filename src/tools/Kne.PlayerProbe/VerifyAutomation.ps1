# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

#requires -Version 7.2
# PowerShell 7 on Windows is the external UIA client. Neither native role can
# satisfy this check by loading a managed UIA provider inside the game.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output, [ValidateSet('Vulkan','OpenGL')][string]$Api='OpenGL')
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$root=(Resolve-Path -LiteralPath $Output).Path
$full=Join-Path $root 'Контроль A-full'
foreach ($mode in 'false','true') {
    $info=[Diagnostics.ProcessStartInfo]::new("$root\$mode\KNE.Player.Native.exe",'"'+$full+'" '+$Api+' --verify-uia')
    $info.UseShellExecute=$false
    $info.RedirectStandardOutput=$true
    $info.RedirectStandardError=$true
    $info.CreateNoWindow=$true
    $player=[Diagnostics.Process]::Start($info)
    try {
        $errors=$player.StandardError.ReadToEndAsync()
        function Wait-Stage([string]$step) {
            while ($true) {
                $read=$player.StandardOutput.ReadLineAsync()
                if (!$read.Wait(15000)) { throw "Timeout waiting for $step" }
                if ($null -eq $read.Result) { throw "Missing $step $($errors.Result)" }
                if ($read.Result -match "^uia $step(?: (\d+))?$") { return $Matches[1] }
            }
        }
        $handle=[IntPtr]([long](Wait-Stage 1))
        function Find-Control([string]$key) {
            $window=[Windows.Automation.AutomationElement]::FromHandle($handle)
            $condition=[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty,$key)
            $control=$window.FindFirst([Windows.Automation.TreeScope]::Children,$condition)
            if (!$control -or !$control.Current.Name -or $control.Current.BoundingRectangle.IsEmpty) { throw "Missing $key" }
            return $control
        }
        function Invoke-Button([string]$key) {
            $button=Find-Control $key
            if ($button.Current.ControlType -ne [Windows.Automation.ControlType]::Button -or !$button.Current.IsEnabled) {
                throw "Incorrect button $key"
            }
            $button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
        }
        if (!(Find-Control 'settings').Current.IsEnabled -or (Find-Control 'continue').Current.IsEnabled) { throw 'Unexpected menu state' }
        Invoke-Button 'start'
        $null=Wait-Stage 3
        Invoke-Button 'answer-1'
        $null=Wait-Stage 5
        $field=Find-Control 'field'
        if (!$field.Current.HasKeyboardFocus -or $field.Current.ControlType -ne [Windows.Automation.ControlType]::Edit) {
            throw 'Input lost focus'
        }
        $value=$field.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)
        $value.SetValue('UIA')
        $limit=[Diagnostics.Stopwatch]::StartNew()
        while ($value.Current.Value -ne 'UIA') {
            if ($limit.Elapsed.TotalSeconds -gt 3) { throw 'SetValue failed' }
            Start-Sleep -Milliseconds 20
        }
        Invoke-Button 'submit'
        $null=Wait-Stage 'prompt'
        if (!(Find-Control 'no').Current.HasKeyboardFocus) { throw 'Unsafe default action' }
        Invoke-Button 'no'
        $null=Wait-Stage 8
        if (!$player.WaitForExit(8000)) { throw 'Timeout closing player' }
        if ($player.ExitCode) { throw "Player failed $($errors.Result)" }
        "Passed UIA $mode $Api"
    } finally {
        if (!$player.HasExited) { $player.Kill($true); $player.WaitForExit() }
        $player.Dispose()
    }
}

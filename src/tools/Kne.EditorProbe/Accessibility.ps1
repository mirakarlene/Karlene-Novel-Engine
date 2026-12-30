# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][Alias('Player')][string]$Editor,
    [Parameter(Mandatory)][string]$Output,
    [ValidateSet('OpenGL','Vulkan')][string]$Api='Vulkan',[switch]$IsolatedChild)
$ErrorActionPreference='Stop'
Add-Type -TypeDefinition ([IO.File]::ReadAllText("$PSScriptRoot/../Kne.PlayerProbe/InputDesktop.cs.txt"))
if (!$IsolatedChild) {
    $root=(New-Item -ItemType Directory -Force -Path "$Output/$Api-$([guid]::NewGuid().ToString('N'))").FullName
    $exit=[InputDesktop]::Run([Environment]::ProcessPath,$PSCommandPath,$root,$Api,(Resolve-Path $Editor).Path,600000)
    Get-Content -LiteralPath "$root/report.log"
    if($exit -ne 0){throw "Native editor probe failed ($exit)"}
    return
}

# Never send global input. Restrict posted mouse messages to the SDL window
# created by this invocation, on the desktop owned by InputDesktop.
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type -Name Win -Namespace KNE -MemberDefinition '
[DllImport("user32")] public static extern bool PostMessageW(IntPtr hwnd,int message,int key,int lparam);'
$null=[InputDesktop]::SetThreadDpiAwarenessContext([IntPtr](-4))
function Test-Workspace([bool]$small){
    $folder=(New-Item -ItemType Directory -Path "$Output/Access-$small").FullName
    Copy-Item "$PSScriptRoot/../../KNE.Tests/Compatibility/Fixtures/C/project.json" $folder
    [IO.File]::WriteAllText("$folder/notes.txt",'Черновик')
    $profile=New-Item -ItemType Directory -Path "$Output/Profile-$small"
    $info=[Diagnostics.ProcessStartInfo]::new($Editor)
    $info.ArgumentList.Add($folder)
    $info.Environment['KNE_EDITOR_PROFILE']=$profile.FullName
    $info.Environment['KNE_EDITOR_API']=$Api
    $info.RedirectStandardError=$true
    $p=[Diagnostics.Process]::Start($info)
    try {
         $log=$p.StandardError.ReadToEndAsync()
         $clock=[Diagnostics.Stopwatch]::StartNew()
         do {
            if($p.HasExited){throw "exit $($p.ExitCode) $($log.Result)"}
            if($clock.Elapsed.TotalSeconds -gt 20){throw 'Editor startup timed out'}
            $hwnd=[InputDesktop]::Find($p.Id)
            Start-Sleep -Milliseconds 80
         } until($hwnd -ne 0)
         [InputDesktop]::Guard($hwnd,$p.Id,$false)
         if ($small){[InputDesktop]::Minimum($hwnd)}
         Start-Sleep -Milliseconds 850
         $ui=[Windows.Automation.AutomationElement]::FromHandle($hwnd)
         $bounds=[InputDesktop]::Bounds($hwnd)
         $dpi=[InputDesktop]::GetDpiForWindow($hwnd)/96
         "API=$Api size=$($bounds[2])x$($bounds[3]) DPI=$dpi"
         if(!$small -and ([math]::Abs($bounds[2]/$dpi-1500) -gt 1 -or [math]::Abs($bounds[3]/$dpi-950) -gt 1)){throw "Normal window size"}
         if($small -and ([math]::Abs($bounds[2]/$dpi-1100) -gt 1 -or [math]::Abs($bounds[3]/$dpi-700) -gt 1)){throw "Minimum window size"}
         if($p.Modules.ModuleName -match '^(PresentationFramework|PresentationCore|wpfgfx|ICSharpCode\.AvalonEdit|KNE\.Tests)'){throw 'WPF module loaded'}
        . "$PSScriptRoot/EditorActions.ps1"
        Open-EditorFile 'notes.txt'
        $element=Find-EditorElement 'code/notes.txt'
        $state=$element.Current
        $box=$state.BoundingRectangle
        "Field $($state.Name) $($state.ControlType.ProgrammaticName) $box"
        if ($state.Name -notlike '*notes.txt*' -or $state.ControlType -ne [Windows.Automation.ControlType]::Edit -or
            !$state.IsEnabled -or !$state.IsKeyboardFocusable -or $state.IsOffscreen -or
            $box.Width -le 0 -or $box.Height -le 0 -or $box.X -lt $bounds[0] -or $box.Y -lt $bounds[1] -or
            $box.Right -gt $bounds[0]+$bounds[2] -or $box.Bottom -gt $bounds[1]+$bounds[3]){throw 'Invalid code field'}
        $edit=$element.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)
        if ($edit.Current.IsReadOnly -or $edit.Current.Value -cne 'Черновик'){throw 'Initial value'}
        $element.SetFocus()
        Start-Sleep -Milliseconds 250
        if (!$element.Current.HasKeyboardFocus){throw 'Code focus'}
        $edit.SetValue('Кириллица 日本語')
        Start-Sleep -Milliseconds 250
        if ($edit.Current.Value -cne 'Кириллица 日本語'){throw 'Unicode input'}
        Invoke-EditorButton file.save_all
        Invoke-EditorButton 'dismiss/notes.txt'
        Open-EditorFile 'notes.txt'
        # The same automation ID now belongs to a different document instance.
        # An old provider must never edit the replacement or dispatch to it.
        try { $edit.SetValue('Устаревший вызов') }
        catch {
            $errorType=$_.Exception.GetBaseException()
            if ($errorType -isnot [Windows.Automation.ElementNotAvailableException] -and
                $errorType -isnot [InvalidOperationException] -and $errorType.HResult -ne -2147220991){throw}
            "Retired provider: $($errorType.GetType().Name)"
        }
        Start-Sleep -Milliseconds 250
        $next=(Find-EditorElement 'code/notes.txt').GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)
        if ($next.Current.Value -cne 'Кириллица 日本語' -or
            [IO.File]::ReadAllText("$folder/notes.txt") -cne 'Кириллица 日本語'){throw 'Stale provider changed the reopened document'}
        $null=[KNE.Win]::PostMessageW($hwnd,16,0,0)
        if(!$p.WaitForExit(6000) -or $p.ExitCode -ne 0){throw 'Exit'}
        'OK'
    }finally{
     if(!$p.HasExited){$p.Kill();$p.WaitForExit()}
     $log.Result
     $p.Dispose()
    }
}
try {
    & {Test-Workspace $false;Test-Workspace $true} *> "$Output/report.log"
} catch {
    $_ | Out-String >> "$Output/report.log"
    $_.ScriptStackTrace >> "$Output/report.log"
    exit 1
}

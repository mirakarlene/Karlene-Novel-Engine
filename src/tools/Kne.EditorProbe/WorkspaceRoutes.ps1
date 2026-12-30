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
[DllImport("user32")] public static extern IntPtr GetWindow(IntPtr hwnd,int cmd);
[DllImport("user32")] public static extern bool IsWindowVisible(IntPtr hwnd);
[DllImport("user32")] public static extern bool IsWindowEnabled(IntPtr hwnd);
[DllImport("user32")] public static extern bool IsIconic(IntPtr hwnd);
[DllImport("user32")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int pid);
[DllImport("user32")] public static extern bool PostMessageW(IntPtr hwnd,int message,int key,int lparam);'
$null=[InputDesktop]::SetThreadDpiAwarenessContext([IntPtr](-4))
function Test-Workspace([bool]$small){
    $folder="$Output/Граф-$small"
    Copy-Item -LiteralPath "$PSScriptRoot/../../KNE.Tests/Compatibility/Fixtures/D" -Destination $folder -Recurse
    $graph='game\scenes\main.knegraph'
    $notes='game\scenes\notes.txt'
    [IO.File]::WriteAllText("$folder/$notes",'Черновик')
    $profile=New-Item -ItemType Directory -Path "$Output/Profile-$small"
    [IO.File]::WriteAllText("$profile/settings.json",'{bad')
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
        function Players {
            Get-Process KNE.Player.Native -ErrorAction SilentlyContinue | Where-Object {$_.Parent.Id -eq $p.Id}
        }
        function Wait-Empty {
            for($i=0;$i -lt 100;$i++){
                if (!(Players)){return}
                Start-Sleep -Milliseconds 100
            }
            throw 'Pending preview survived'
        }
        $second=[Diagnostics.Process]::Start($info)
        try {
            for($i=0;$i -lt 100;$i++){
                $duplicate=[InputDesktop]::FindOwned($second.Id,[IntPtr]::Zero)
                if($duplicate -ne [IntPtr]::Zero){break}
                Start-Sleep -Milliseconds 100
            }
            [InputDesktop]::Guard($duplicate,$second.Id,$false)
            $ui=[Windows.Automation.AutomationElement]::FromHandle($duplicate)
            if ((Find-EditorElement message).Current.Name -notlike '*уже запущен*'){throw 'Missing duplicate warning'}
            $null=[KNE.Win]::PostMessageW($duplicate,16,0,0)
            if (!$second.WaitForExit(6000) -or $second.ExitCode){throw 'Duplicate exit'}
        } finally {
            if(!$second.HasExited){$second.Kill($true)}
            $second.Dispose()
        }
        if ([IO.File]::ReadAllText("$profile/settings.json") -cne '{bad'){throw 'Profile overwritten'}
        'R12 malformed profile and duplicate'
        $ui=[Windows.Automation.AutomationElement]::FromHandle($hwnd)
        Open-EditorFile game
        Open-EditorFile game\scenes
        Open-EditorFile $graph
        $box=(Find-EditorElement canvas).Current.BoundingRectangle
        [InputDesktop]::Click($hwnd,$p.Id,$false,[int]($box.X+362*$dpi),[int]($box.Y+65*$dpi))
        Set-Text answer0 'К морю'
        Invoke-EditorButton navigation.files
        Open-EditorFile $notes
        Set-Text "code/$notes" 'Новая версия'
        Invoke-EditorButton navigation.files
        Open-EditorFile $graph
        $tabs=$ui.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.Condition]::TrueCondition) |
            Where-Object {$_.Current.AutomationId -like 'document/*'}
        if (@($tabs).Count -ne 2){throw 'Duplicate document'}
        if ((Find-EditorElement answer0).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value -cne 'К морю'){throw 'Lost edit'}
        Invoke-EditorButton "dismiss/$graph"
        Confirm-EditorDialog cancel
        $ui=[Windows.Automation.AutomationElement]::FromHandle($hwnd)
        Invoke-EditorButton file.save_all
        if ([IO.File]::ReadAllText("$folder/$notes") -cne 'Новая версия' -or
            (Get-Content "$folder/$graph" -Raw|ConvertFrom-Json).Nodes[1].Options[0].Text -cne 'К морю'){throw 'Save all'}
        Invoke-EditorButton "dismiss/$graph"
        Invoke-EditorButton "dismiss/$notes"
        Open-EditorFile $graph
        $box=(Find-EditorElement canvas).Current.BoundingRectangle
        [InputDesktop]::Click($hwnd,$p.Id,$false,[int]($box.X+362*$dpi),[int]($box.Y+65*$dpi))
        if ((Find-EditorElement answer0).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value -cne 'К морю'){throw 'Reopen graph'}
        Invoke-EditorButton navigation.files
        Open-EditorFile $notes
        if ((Find-EditorElement "code/$notes").GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value -cne 'Новая версия'){throw 'Reopen notes'}
        'R01 two tabs, reopen, cancel, save all, reload'
        foreach ($command in 'code-preview','code-test','code-embed'){
            Invoke-EditorButton "document/$graph"
            # Cache both providers first. Do not lose the race to a slow
            # second UIA tree walk while the preview is starting.
            $next=(Find-EditorElement "document/$notes").Current.BoundingRectangle
            $action=(Find-EditorElement $command).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern)
            $action.Invoke()
            $preview=$null
            for($i=0;$i -lt 80;$i++){
                $preview=Players | Select-Object -First 1
                if ($preview){break}
                Start-Sleep -Milliseconds 10
            }
            if(!$preview -or [InputDesktop]::Find($preview.Id) -ne 0){throw "No pending $command"}
            "Switch $command PID=$($preview.Id) after $([int]([DateTime]::Now-$preview.StartTime).TotalMilliseconds) ms"
            [InputDesktop]::Click($hwnd,$p.Id,$false,[int]($next.X+24),[int]($next.Y+20))
            $null=Find-EditorElement "code/$notes"
            Wait-Empty
            if([KNE.Win]::GetWindow($hwnd,5) -ne [IntPtr]::Zero){throw 'Orphaned child'}
            "R03 cancelled $command"
        }
        Invoke-EditorButton home
        $null=Find-EditorElement file.open
        Wait-Empty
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

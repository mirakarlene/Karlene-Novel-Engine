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
    # A test-only console host runs the published entry point. Its stdin
    # supplies physical SDL scancodes when Win32 drops background WM_KEYDOWN.
    Copy-Item "$PSScriptRoot/AutomationHost.cs.txt" "$root/AutomationHost.cs"
    dotnet build "$root/AutomationHost.cs" -c Release -o "$root/runner" -p:NuGetAudit=false -p:PublishAot=false -p:JsonSerializerIsReflectionEnabledByDefault=true
    if($LASTEXITCODE){throw "Cannot build the SDL input host"}
    $exit=[InputDesktop]::Run([Environment]::ProcessPath,$PSCommandPath,$root,$Api,(Resolve-Path $Editor).Path,600000)
    Get-Content -LiteralPath "$root/report.log"
    if($exit -ne 0){throw "Native editor probe failed ($exit)"}
    return
}

# Never send global input. Restrict posted mouse messages to the SDL window
# created by this invocation, on the desktop owned by InputDesktop.
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type -Name Win -Namespace KNE -MemberDefinition '
[DllImport("user32")] public static extern IntPtr GetWindow(IntPtr hwnd,int flag);
[DllImport("user32")] public static extern bool PostMessageW(IntPtr hwnd,int message,int key,int lparam);'
$null=[InputDesktop]::SetThreadDpiAwarenessContext([IntPtr](-4))
function Test-Workspace([bool]$small){
    $folder="$Output/Проект-$small"
    New-Item $folder -ItemType Directory -Force | Out-Null
    '{"name":"KNE Test","kne_format_version":2}'|Set-Content "$folder/project.json"
    'local counter = 1'|Set-Content "$folder/code.lua"
    '{"FunctionName":"main","Nodes":[{"Id":"start","Kind":"Start","X":5,"Y":60,"Next":"pick"},{"Id":"pick","Kind":"Choice","X":260,"Y":60,"Text":"Вопрос","Options":[{"Text":"Да"},{"Text":"Нет"}]}]}' | Set-Content "$folder/main.knegraph"
    $info=[Diagnostics.ProcessStartInfo]::new("$Output/runner/AutomationHost.exe")
    $info.CreateNoWindow=$true
    $info.RedirectStandardInput=$true
    $info.ArgumentList.Add($Editor)
    $info.ArgumentList.Add($folder)
    $info.Environment['KNE_EDITOR_API']=$Api
    $info.RedirectStandardError=$true
    $profileDir="$Output/Profile-$small"
    $info.Environment['KNE_EDITOR_PROFILE']=$profileDir
    New-Item $profileDir -ItemType Directory -Force | Out-Null
    '{"Editor":{"AutosaveMinutes":1,"Toasts":false,"ShowWorkTime":true},"Hotkeys":{"general.settings":"F7"},"Theme":"light","ShowGraphGrid":true,"AccessibilityMode":"high_contrast","Graphics":{"VSync":false}}'|Set-Content "$profileDir/settings.json"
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
        function Find-Item([string]$id) {
           $cond=[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty,$id)
           for($i=0;$i -lt 100;$i++){
            if ($i -gt 0 -and $i%10 -eq 0) { $ui=[Windows.Automation.AutomationElement]::FromHandle($hwnd) }
            $el=$ui.FindFirst([Windows.Automation.TreeScope]::Descendants,$cond)
            if($el){return $el}
            Start-Sleep -Milliseconds 80
           }
           throw "Missing $id"
        }

        function Invoke-Item([string]$id) {
           (Find-Item $id).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
           Start-Sleep -Milliseconds 250
        }
        function Open-Item([string]$file) {
           [InputDesktop]::Guard($hwnd,$p.Id,$false)
           $rect=(Find-Item "file/$file").Current.BoundingRectangle
           $b=[InputDesktop]::Bounds($hwnd)
           $xy=([int]($rect.X+$rect.Width/2)-$b[0]) -bor (([int]($rect.Y+$rect.Height/2)-$b[1]) -shl 16)
           $null=[KNE.Win]::PostMessageW($hwnd,512,0,$xy)
           $null=[KNE.Win]::PostMessageW($hwnd,516,2,$xy)
           $null=[KNE.Win]::PostMessageW($hwnd,517,0,$xy)
           Invoke-Item 'menu/0'
        }

        function Send-Function([IntPtr]$owner,[int]$index){
            [InputDesktop]::Guard($owner,$p.Id,$false)
            # First SDL window is the workspace. Its first child edits shortcuts.
            $number=if ($owner -eq $hwnd){1}else{2}
            $p.StandardInput.WriteLine("$number $index")
            Start-Sleep -Milliseconds 480
        }
        function Get-Child([IntPtr]$owner) {
            for($i=0;$i -lt 50;$i++){
                $child=if($owner -eq $hwnd){[InputDesktop]::FindOwned($p.Id,$owner)}else{[KNE.Win]::GetWindow($owner,6)}
                if($child -ne 0){
                    if($small -and $owner -eq $hwnd){[InputDesktop]::Minimum($child,600,380)}
                    Start-Sleep -Milliseconds 450
                    return $child
                }
                Start-Sleep -Milliseconds 100
            }
            throw 'No modal window'
        }
        function Assert-Dialog([IntPtr]$handle,[int]$height,[int]$minimum) {
            $b=[InputDesktop]::Bounds($handle)
            $scale=[InputDesktop]::GetDpiForWindow($handle)/96
            $w=if($small){620}else{850}
            $h=if($small){$minimum}else{$height}
            if([math]::Abs($b[2]/$scale-$w) -gt 1 -or [math]::Abs($b[3]/$scale-$h) -gt 1){throw "Unexpected dialog size $b at $scale"}
        }
        function Click-Row([IntPtr]$owner,[string]$key) {
            $r=(Find-Item $key).Current.BoundingRectangle
            [InputDesktop]::Click($owner,$p.Id,$false,[int]($r.X+$r.Width/2),[int]($r.Y+$r.Height/2))
            Start-Sleep -Milliseconds 300
        }
        Open-Item main.knegraph
        $null=Find-Item canvas
        Send-Function $hwnd 7
        Invoke-Item next
        Invoke-Item next
        Invoke-Item clearCache
        Invoke-Item save
        Invoke-Item back
        $null=Find-Item canvas
        Invoke-Item navigation.files
        Open-Item code.lua
        $null=Find-Item 'code/code.lua'
        (Find-Item status).Current.Name
        Start-Sleep -Milliseconds 500
        Send-Function $hwnd 7
        Invoke-Item keysOpen
        $modal=Get-Child $hwnd
        $ui=[Windows.Automation.AutomationElement]::FromHandle($modal)
        Assert-Dialog $modal 600 420
        "Shortcuts $($ui.Current.BoundingRectangle)"
        Click-Row $modal 'bind/file.save'
        Send-Function $modal 8
        Invoke-Item confirm
        Invoke-Item accept
        $ui=[Windows.Automation.AutomationElement]::FromHandle($hwnd)
        Invoke-Item save
        if ((Get-Content "$profileDir/settings.json" -Raw|ConvertFrom-Json).Hotkeys.'file.save' -ne 'F8'){throw 'Remapping failed'}
        Invoke-Item back
        $edit=(Find-Item 'code/code.lua').GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)
        $edit.SetValue("local counter = 2")
        Send-Function $hwnd 8
        if ((Get-Content "$folder/code.lua" -Raw).Trim() -ne 'local counter = 2'){throw 'Save shortcut'}
        $edit.SetValue("local counter = 3")
        'Waiting for scheduled autosave'
        for($i=0;$i -lt 75;$i++){
            if (@(Get-ChildItem "$profileDir/autosave" -Filter *.zip -Recurse -ErrorAction SilentlyContinue).Count -ge 2){break}
            Start-Sleep -Seconds 1
        }
        if ((Get-Content "$folder/code.lua" -Raw).Trim() -ne 'local counter = 3'){throw 'Autosave'}
        Send-Function $hwnd 7
        Invoke-Item backupNow
        if (@(Get-ChildItem "$profileDir/backups" -Filter *.zip -Recurse).Count -lt 2){throw 'Backup'}
        Invoke-Item versionsOpen
        $modal=Get-Child $hwnd
        $ui=[Windows.Automation.AutomationElement]::FromHandle($modal)
        Assert-Dialog $modal 550 400
        "History $($ui.Current.BoundingRectangle)"
        Click-Row $modal 'versions/1'
        Invoke-Item restore
        $question=Get-Child $modal
        $ui=[Windows.Automation.AutomationElement]::FromHandle($question)
        Invoke-Item yes
        $ui=[Windows.Automation.AutomationElement]::FromHandle($hwnd)
        Invoke-Item back
        if ((Get-Content "$folder/code.lua" -Raw).Trim() -ne 'local counter = 2'){throw 'Restore on disk'}
        $value=(Find-Item 'code/code.lua').GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value
        if ($value.Trim() -ne 'local counter = 2'){throw 'Restore tab'}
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

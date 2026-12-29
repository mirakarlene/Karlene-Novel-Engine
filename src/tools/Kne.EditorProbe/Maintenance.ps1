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
[DllImport("user32")] public static extern IntPtr GetWindow(IntPtr hwnd,int flag);
[DllImport("user32")] public static extern bool PostMessageW(IntPtr hwnd,int message,int key,int lparam);'
$null=[InputDesktop]::SetThreadDpiAwarenessContext([IntPtr](-4))
function Test-Workspace([bool]$small){
    $folder="$Output/Проект-$small"
    New-Item $folder -ItemType Directory | Out-Null
    '{"name":"KNE Test","kne_format_version":2}'|Set-Content "$folder/project.json"
    $folder=(Resolve-Path $folder).Path
    $store=(New-Item "$Output/Slots-$small" -ItemType Directory).FullName
    New-Item "$folder/engine","$store/diagnostics","$folder/saves" -ItemType Directory | Out-Null
    @{saves_path=$store;persistent_location='saves'} | ConvertTo-Json | Set-Content "$folder/engine/performance.json"
    '{"Version":1,"Launches":7,"Values":{"gold":1}}' | Set-Content "$store/persistent","$folder/saves/persistent"
    $owned="$store/diagnostics/crash-20260910-171310-$('a'*32).json"
    $foreign="$store/diagnostics/crash-20260910-171310-$('b'*32).json"
    @{ProjectPath=$folder} |ConvertTo-Json |Set-Content $owned
    @{ProjectPath=$store} |ConvertTo-Json |Set-Content $foreign
    $data=@{Version=1;ProjectPath=$folder;Seed=9;Fingerprint='test';History=@();Frame=@{Speaker='A';Text='Text';Options=@()};State=@{}}
    $data|ConvertTo-Json -Depth 6|Set-Content "$store/first.json"
    $data.ProjectPath=$store
    $data|ConvertTo-Json -Depth 6|Set-Content "$store/other.json"
    'not a slot' | Set-Content "$store/broken.json"
    $info=[Diagnostics.ProcessStartInfo]::new($Editor)
    $info.ArgumentList.Add($folder)
    $info.Environment['KNE_EDITOR_PROFILE']="$Output/Profile"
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
        function Find-Item([string]$id) {
           $cond=[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty,$id)
           for($i=0;$i -lt 100;$i++){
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
        function Child([IntPtr]$owner){
            for($i=0;$i -lt 100;$i++){
                $child=if($owner -eq $hwnd){[InputDesktop]::FindOwned($p.Id,$owner)}else{[KNE.Win]::GetWindow($owner,6)}
                if ($child -ne 0){
                    [InputDesktop]::Guard($child,$p.Id,$false)
                    Start-Sleep -Milliseconds 400
                    return $child
                }
                Start-Sleep -Milliseconds 100
            }
            throw 'Missing dialog'
        }
        Invoke-Item project
        $modal=Child $hwnd
        if($small){[InputDesktop]::Minimum($modal);Start-Sleep -Milliseconds 400}
        $ui=[Windows.Automation.AutomationElement]::FromHandle($modal)
        "Project settings $($ui.Current.BoundingRectangle)"
        Invoke-Item next
        function Confirm-Command($name,$choice,$target) {
            Invoke-Item $name
            $question=Child $modal
            $ui=[Windows.Automation.AutomationElement]::FromHandle($question)
            $prompt=(Find-Item text).Current.Name
            if(!$prompt.Contains($target)){throw "Wrong path: $prompt"}
            Invoke-Item $choice
            "$name $choice"
        }
        Confirm-Command reportsDelete no $store
        if(!(Test-Path $owned)){throw 'Cancel failed'}
        Confirm-Command reportsDelete yes $store
        if((Test-Path $owned) -or !(Test-Path $foreign)){throw 'Wrong reports removed'}
        Confirm-Command clear yes $store
        $state=Get-Content "$store/persistent" -Raw |ConvertFrom-Json
        if($state.Launches -ne 7 -or $state.Values.gold -or !(Test-Path "$store/first.json")){throw 'Wrong persistent data'}
        if(!(Get-Content "$folder/saves/persistent" -Raw).Contains('gold')){throw 'Touched local saves'}
        Invoke-Item danger
        Confirm-Command reset yes $store
        if((Test-Path "$store/first.json") -or !(Test-Path "$store/other.json") -or !(Test-Path "$store/broken.json")){throw 'Wrong slots removed'}
        Confirm-Command delete yes $folder
        Invoke-Item delete
        Invoke-Item danger
        Invoke-Item danger
        Confirm-Command delete yes $folder
        # Read the action once after arming. Invoke still traverses the
        # real UIA provider and the SDL event loop for every single click.
        $remove=(Find-Item delete).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern)
        for($i=1;$i -lt 72;$i++){
            $remove.Invoke()
            Start-Sleep -Milliseconds 100
        }
        if(!(Test-Path "$folder/project.json") -or (Find-Item count).Current.Name -notmatch ' 1$'){throw 'Premature deletion or wrong count'}
        Invoke-Item delete
        $ui=[Windows.Automation.AutomationElement]::FromHandle($hwnd)
        $null=Find-Item new
        if((Test-Path $folder) -or !(Test-Path $foreign)){throw 'Wrong deletion scope'}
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

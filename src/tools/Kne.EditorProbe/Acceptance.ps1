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
    $folder="$Output/Проект-$small"
    Copy-Item -LiteralPath "$PSScriptRoot/../../KNE.Tests/Compatibility/Fixtures/C" -Destination $folder -Recurse
    Copy-Item -LiteralPath "$PSScriptRoot/../../KNE.Tests/Compatibility/Fixtures/B/game/scenes/chapter.knegraph" -Destination "$folder/game/scenes"
    $krl="game\scenes\main.krl"
    $graph="game\scenes\chapter.knegraph"
    # Identical node IDs across different graphs must not alias UIA providers.
    $other="game\scenes\other.knegraph"
    $otherSource=[IO.File]::ReadAllText("$folder/$graph").Replace('chapter','other').Replace('Граф','Другая схема')
    [IO.File]::WriteAllText("$folder/$other",$otherSource)
    $settings=@{build_shell="lidara";release_mode="framework_dependent";release_path="$Output/Release";save_location="local";game_id=[guid]::NewGuid().ToString("N")}
    $settings|ConvertTo-Json|Set-Content "$folder/engine/build.json"
    $profile=New-Item -ItemType Directory -Path "$Output/Profile-$small"
    @{Editor=@{PlayerApi=$Api.ToLowerInvariant()}} |ConvertTo-Json|Set-Content "$profile/settings.json"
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
        function Find-EditorElement([string]$id) {
           $cond=[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty,$id)
           for($i=0;$i -lt 15;$i++){
            $el=$ui.FindFirst([Windows.Automation.TreeScope]::Descendants,$cond)
            if($el){return $el}
            Start-Sleep -Milliseconds 80
           }
           $ids=$ui.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.Condition]::TrueCondition) | ForEach-Object {$_.Current.AutomationId}
           throw "Missing $id · $ids"
        }

        function Invoke-EditorButton([string]$id) {
           (Find-EditorElement $id).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
           Start-Sleep -Milliseconds 250
        }
        function Open-EditorFile([string]$file) {
           [InputDesktop]::Guard($hwnd,$p.Id,$false)
           $rect=(Find-EditorElement "file/$file").Current.BoundingRectangle
           $b=[InputDesktop]::Bounds($hwnd)
           $xy=([int]($rect.X+$rect.Width/2)-$b[0]) -bor (([int]($rect.Y+$rect.Height/2)-$b[1]) -shl 16)
           $null=[KNE.Win]::PostMessageW($hwnd,512,0,$xy)
           $null=[KNE.Win]::PostMessageW($hwnd,516,2,$xy)
           $null=[KNE.Win]::PostMessageW($hwnd,517,0,$xy)
           Invoke-EditorButton 'menu/0'
        }
        function Set-Text([string]$id,[string]$text) {
           $field=(Find-EditorElement $id).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)
           $field.SetValue($text)
           Start-Sleep -Milliseconds 250
        }
        function Confirm-EditorDialog([string]$action) {
           "Dialog $action"
           $button=[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty,$action)
           for ($i=0;$i -lt 50;$i++) {
              $modal=[InputDesktop]::FindOwned($p.Id,$hwnd)
              if ($modal -ne [IntPtr]::Zero) {
                  if ($i -eq 0) { "Modal $modal" }
                  $child=[Windows.Automation.AutomationElement]::FromHandle($modal)
                  if ($i -eq 0) { "Provider $($child.Current.Name)" }
                  $answer=$child.FindFirst([Windows.Automation.TreeScope]::Descendants,$button)
                  if ($answer) {
                      $box=$answer.Current.BoundingRectangle
                      "Press $action $box"
                      [InputDesktop]::Click($modal,$p.Id,$false,[int]($box.X+$box.Width/2),[int]($box.Y+$box.Height/2))
                      Start-Sleep -Milliseconds 300
                      return
                  }
              }
              Start-Sleep -Milliseconds 100
           }
           throw "Missing modal action $action"
        }
        Open-EditorFile game
        Open-EditorFile game\scenes
        Open-EditorFile $graph
        $box=(Find-EditorElement canvas).Current.BoundingRectangle
        [InputDesktop]::Click($hwnd,$p.Id,$false,[int]($box.X+340*$dpi),[int]($box.Y+28*$dpi))
        Start-Sleep -Milliseconds 400
        $null=Find-EditorElement body
        Invoke-EditorButton detach-inspector
        $props=[InputDesktop]::FindOwned($p.Id,$hwnd)
        [InputDesktop]::Guard($props,$p.Id,$false)
        if ($small){[InputDesktop]::Minimum($props,320,320)}
        Start-Sleep -Milliseconds 600
        $size=[InputDesktop]::Bounds($props)
        "Inspector $size"
        $expected=if($small){@(320,320)}else{@(420,580)}
        if([math]::Abs($size[2]/$dpi-$expected[0]) -gt 1 -or [math]::Abs($size[3]/$dpi-$expected[1]) -gt 1){throw 'Inspector size'}
        $main=$ui
        $ui=[Windows.Automation.AutomationElement]::FromHandle($props)
        $stale=(Find-EditorElement body).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)
        Set-Text body 'Черновик графа'
        $ui=$main
        Invoke-EditorButton navigation.files
        if ([KNE.Win]::IsWindowVisible($props)){throw 'Inspector still visible'}
        Open-EditorFile $other
        $box=(Find-EditorElement canvas).Current.BoundingRectangle
        [InputDesktop]::Click($hwnd,$p.Id,$false,[int]($box.X+340*$dpi),[int]($box.Y+28*$dpi))
        Start-Sleep -Milliseconds 400
        if (![KNE.Win]::IsWindowVisible($props)){throw 'Inspector not reused'}
        $ui=[Windows.Automation.AutomationElement]::FromHandle($props)
        try {$stale.SetValue('stale')} catch {}
        if ((Find-EditorElement body).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value -ne 'Другая схема'){throw 'Cross-document provider'}
        $ui=$main
        Invoke-EditorButton "dismiss/$other"
        Invoke-EditorButton navigation.files
        Open-EditorFile $krl
        $original=[IO.File]::ReadAllText("$folder/$krl")
        Set-Text "code/$krl" ($original.Replace('Инверсия','Черновик текста'))
        Invoke-EditorButton "document/$graph"
        if (![KNE.Win]::IsWindowVisible($props)){throw 'Inspector hidden'}
        try {$stale.SetValue('stale')} catch {}
        $null=[KNE.Win]::PostMessageW($props,16,0,0)
        Start-Sleep -Milliseconds 600
        if((Find-EditorElement body).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value -ne 'Черновик графа'){throw 'Lost or stale edit'}
        Invoke-EditorButton code-undo
        Invoke-EditorButton code-redo
        "Detached inspector, stale provider, reattach and history"
        Invoke-EditorButton "document/$krl"
        $separate=@{}
        if (!$small) {
            # Only enumerate children of this test's editor. Each ready preview
            # must keep its own player even while the embedded one is running.
            foreach($action in 'code-test','code-preview'){
                Invoke-EditorButton $action
                for($i=0;$i -lt 150;$i++){
                    $child=Get-Process KNE.Player.Native -ErrorAction SilentlyContinue |
                        Where-Object {$_.Parent.Id -eq $p.Id -and !$separate.ContainsKey($_.Id)} |Select-Object -First 1
                    if($child){
                        $handle=[InputDesktop]::Find($child.Id)
                        if ($handle -ne [IntPtr]::Zero) {
                            [InputDesktop]::Guard($handle,$child.Id,$false)
                            $separate[$child.Id]=$handle
                            break
                        }
                    }
                    Start-Sleep -Milliseconds 100
                }
                if (!$child -or !$separate.ContainsKey($child.Id)){throw "No $action window"}
            }
        }
        Invoke-EditorButton code-embed
        $area=(Find-EditorElement testing-surface).Current.BoundingRectangle
        for($i=0;$i -lt 150;$i++){
            $view=[KNE.Win]::GetWindow($hwnd,5)
            if($view -ne [IntPtr]::Zero -and [KNE.Win]::IsWindowVisible($view)){break}
            if([InputDesktop]::FindOwned($p.Id,$hwnd) -ne [IntPtr]::Zero){throw 'Preview error dialog'}
            Start-Sleep -Milliseconds 100
        }
        $gameId=0
        if(![KNE.Win]::GetWindowThreadProcessId($view,[ref]$gameId) -or $gameId -eq $p.Id){throw 'No player child'}
        $game=Get-Process -Id $gameId
        if($game.ProcessName -ne 'KNE.Player.Native' -or $game.Modules.ModuleName -match 'PresentationFramework|wpfgfx|AvalonEdit|KNE.Editor'){throw 'Unexpected player'}
        Start-Sleep -Milliseconds 800
        $b=[InputDesktop]::Bounds($view)
        "Testing $area · child $b"
        for($i=0;$i -lt 4;$i++){
            if([Math]::Abs($b[$i]-@($area.X,$area.Y,$area.Width,$area.Height)[$i]) -gt 1){throw 'Preview bounds'}
        }
        $scale=[Math]::Min($b[2]/1280,$b[3]/784)
        [InputDesktop]::Click($view,$gameId,$false,[int]($b[0]+$b[2]/2+480*$scale),[int]($b[1]+$b[3]/2+358*$scale))
        Start-Sleep -Milliseconds 700
        $gameUi=[Windows.Automation.AutomationElement]::FromHandle($view)
        $names=$gameUi.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.Condition]::TrueCondition) | ForEach-Object {$_.Current.Name}
        $names
        if (!($names -match 'Черновик текста')){throw 'Wrong preview frame'}
        foreach($command in 0xF020,0xF120){
            $null=[KNE.Win]::PostMessageW($hwnd,0x112,$command,0)
            for ($i=0;$i -lt 40 -and [KNE.Win]::IsIconic($hwnd) -ne ($command -eq 0xF020);$i++){Start-Sleep -Milliseconds 100}
            if ([KNE.Win]::IsIconic($hwnd) -ne ($command -eq 0xF020)){throw "Window command $command"}
        }
        Invoke-EditorButton project
        if ([KNE.Win]::IsWindowEnabled($view)){throw 'Player accepts input under dialog'}
        Confirm-EditorDialog cancel
        if (![KNE.Win]::IsWindowEnabled($view)){throw 'Blocked after dialog'}
        $ui=[Windows.Automation.AutomationElement]::FromHandle($hwnd)
        if (![KNE.Win]::IsWindowVisible($view)){throw 'Preview lost after modal'}
        $tabs=$ui.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.Condition]::TrueCondition)
        $testId=($tabs | Where-Object {$_.Current.AutomationId -like 'document/testing:*'} | Select-Object -First 1).Current.AutomationId
        if(!$testId){throw 'Missing testing tab'}
        Invoke-EditorButton "document/$graph"
        if ([KNE.Win]::IsWindowVisible($view)){throw 'Player obscures graph'}
        Invoke-EditorButton $testId
        if (![KNE.Win]::IsWindowVisible($view)){throw 'Player not restored'}
        Invoke-EditorButton ($testId.Replace('document/','dismiss/'))
        if(!$game.WaitForExit(10000)){throw 'Preview process survived'}
        foreach($entry in $separate.GetEnumerator()){
            $child=Get-Process -Id $entry.Key
            [InputDesktop]::Guard($entry.Value,$child.Id,$false)
            [InputDesktop]::Minimum($entry.Value)
            $null=[KNE.Win]::PostMessageW($entry.Value,16,0,0)
            if (!$child.WaitForExit(8000) -or $child.ExitCode){throw 'Separate preview exit'}
            "Separate preview $($entry.Key) OK"
        }
        if([IO.File]::ReadAllText("$folder/$krl") -ne $original -or (Test-Path "$folder/saves")){throw 'Preview wrote project'}
        Invoke-EditorButton file.save_all
        if([IO.File]::ReadAllText("$folder/$other") -cne $otherSource -or
            [IO.File]::ReadAllText("$folder/$krl") -notmatch 'Черновик текста' -or
            (Get-Content "$folder/$graph" -Raw|ConvertFrom-Json).Nodes[1].Text -ne 'Черновик графа'){throw 'Save all'}
        if (!$small) {
            Invoke-EditorButton debug.build
            Confirm-EditorDialog continue
            $release="$Output/Release/release-framework_dependent"
            for($i=0;$i -lt 180;$i++){
                Start-Sleep -Seconds 1
                $errorWindow=[InputDesktop]::FindOwned($p.Id,$hwnd)
                if($errorWindow -ne [IntPtr]::Zero){
                    $message=[Windows.Automation.AutomationElement]::FromHandle($errorWindow)
                    $message.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.Condition]::TrueCondition) |
                        ForEach-Object {$_.Current.Name}
                    throw 'Build failed'
                }
                $zip=Get-ChildItem "$release/*.zip" -ErrorAction SilentlyContinue|Select-Object -First 1
                if ($zip){break}
            }
            if(!$zip){throw 'Release timeout'}
            [IO.Compression.ZipFile]::ExtractToDirectory($zip.FullName,"$Output/Standalone")
            $exe=Get-ChildItem "$Output/Standalone/*.exe"|Select-Object -First 1
            if(!$exe){throw 'Missing EXE'}
            $launch=[Diagnostics.ProcessStartInfo]::new($exe.FullName)
            $launch.Environment['KNE_PLAYER_API']=$Api
            $launch.WorkingDirectory=$exe.DirectoryName
            $launch.RedirectStandardError=$true
            $player=[Diagnostics.Process]::Start($launch)
            try {
                for($i=0;$i -lt 150;$i++){
                    if($player.HasExited){throw $player.StandardError.ReadToEnd()}
                    $win=[InputDesktop]::Find($player.Id)
                    if ($win -ne [IntPtr]::Zero){break}
                    Start-Sleep -Milliseconds 100
                }
                [InputDesktop]::Guard($win,$player.Id,$false)
                . "$PSScriptRoot/../Kne.PlayerProbe/InputActions.ps1"
                function Step([string]$message){Write-Host $message}
                $window=$win
                $playerProcess=$player
                $errors=$player.StandardError.ReadToEndAsync()
                $Interactive=$false
                Click-Control start
                $null=Control speaker 'Мира'
                Click-Control body
                $null=Control body 'Черновик текста'
                if ($player.Modules.ModuleName -match 'PresentationFramework|wpfgfx|AvalonEdit|KNE.Editor'){throw 'Editor in player'}
                $null=[KNE.Win]::PostMessageW($win,16,0,0)
                if(!$player.WaitForExit(8000) -or $player.ExitCode){throw 'Standalone exit'}
                "Standalone OK"
            } finally {
                if(!$player.HasExited){$player.Kill($true)}
                $player.Dispose()
            }
        }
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

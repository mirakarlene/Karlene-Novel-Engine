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
    $folder="$Output/Проект-$small"
    New-Item $folder -ItemType Directory -Force | Out-Null
    '{"name":"KNE Test","kne_format_version":2}'|Set-Content "$folder/project.json"
    'local counter = 1'|Set-Content "$folder/code.lua"
    '{"FunctionName":"main","Nodes":[{"Id":"start","Kind":"Start","X":5,"Y":60,"Next":"pick"},{"Id":"pick","Kind":"Choice","X":260,"Y":60,"Text":"Вопрос","Options":[{"Text":"Да"},{"Text":"Нет"}]}]}' | Set-Content "$folder/main.knegraph"
    $shader=if ($small){'loop.kneshader'}else{'identity.kneshader'}
    Copy-Item -LiteralPath "$PSScriptRoot/../../KNE.Tests/Phase2/Inputs/$shader" -Destination $folder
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
        Open-Item $shader
        Invoke-Item code-shader
        for($i=0;$i -lt 100;$i++){
            $view=[InputDesktop]::FindOwned($p.Id,$hwnd)
            if ($view -ne [IntPtr]::Zero) {break}
            Start-Sleep -Milliseconds 100
        }
        if ($view -eq [IntPtr]::Zero) {throw 'No shader preview'}
        if ($small) {[InputDesktop]::Minimum($view)}
        Start-Sleep -Milliseconds 700
        $ui=[Windows.Automation.AutomationElement]::FromHandle($view)
        $null=Find-Item texture
        $status=Find-Item status
        "Shader $shader · $($status.Current.Name)"
        if ($small) {
            if ($status.Current.Name -notmatch 'negative') {throw 'Expected shader cycle at negative'}
            $status.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
        } else {
            if ($status.Current.Name -ne $shader) {throw 'Identity shader compilation failed'}
            $null=[KNE.Win]::PostMessageW($view,16,0,0)
        }
        Start-Sleep -Milliseconds 600
        if ([InputDesktop]::FindOwned($p.Id,$hwnd) -ne [IntPtr]::Zero){throw 'Preview not closed'}
        $ui=[Windows.Automation.AutomationElement]::FromHandle($hwnd)
        Invoke-Item code-close
        Invoke-Item navigation.files
        Open-Item main.knegraph
        Start-Sleep -Milliseconds 700
        $box=(Find-Item canvas).Current.BoundingRectangle
        [InputDesktop]::Click($hwnd,$p.Id,$false,[int]($box.X+300*$dpi),[int]($box.Y+80*$dpi))
        Start-Sleep -Milliseconds 400
        function Set-Text([string]$id,[string]$text) {
           $field=(Find-Item $id).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)
           $field.SetValue($text)
           Start-Sleep -Milliseconds 250
        }
        $inspector=(Find-Item 'inspector/1').Current.BoundingRectangle
        if ([Math]::Abs($inspector.Width/$dpi-210) -gt 1 -or [Math]::Abs(($inspector.Left-$box.Right)/$dpi-8) -gt 1) {throw 'Graph geometry'}
        if (!(Find-Item 'debug.build').Current.IsEnabled) {throw 'Missing release command'}
        Set-Text 'answer0' 'Ответ А'
        if($small){
            # The dock command consumes one row. Scroll the inspector itself
            # before invoking the last button via its visible UIA provider.
            $x=[int]($inspector.X+60*$dpi)
            $y=[int]($inspector.Y+75*$dpi)
            $null=[KNE.Win]::PostMessageW($hwnd,512,0,(($x-$bounds[0]) -bor (($y-$bounds[1]) -shl 16)))
            $null=[KNE.Win]::PostMessageW($hwnd,522,(-480 -shl 16),($x -bor ($y -shl 16)))
            Start-Sleep -Milliseconds 350
        }
        Invoke-Item 'answer-add'
        Set-Text 'answer2' 'Ответ В'
        Invoke-Item 'code-undo'
        Invoke-Item 'code-redo'
        Invoke-Item 'code-save'
        $graph=(Get-Content "$folder/main.knegraph" -Raw|ConvertFrom-Json)
        $graph.Nodes[1].Options.Text
        if ($graph.Nodes[1].Options[2].Text -ne "Ответ В" -or $graph.Nodes[1].Options[0].Text -ne "Ответ А") {throw 'graph'}
        Invoke-Item navigation.files
        Open-Item code.lua
        Set-Text 'code/code.lua' 'local counter = 777'
        Invoke-Item 'code-save'
        Get-Content "$folder/code.lua"
        if ((Get-Content "$folder/code.lua" -Raw).Trim() -ne 'local counter = 777'){throw 'code'}
        function Select-Mode([string]$id) {
            $box=(Find-Item $id).Current.BoundingRectangle
            [InputDesktop]::Click($hwnd,$p.Id,$false,[int]($box.X+$box.Width/2),[int]($box.Y+$box.Height/2))
            Start-Sleep -Milliseconds 400
        }
        Select-Mode mode-graph
        $null=Find-Item canvas
        if (!(Test-Path "$folder/code.vlua")) {throw 'No visual Lua file'}
        Select-Mode mode-code
        $null=Find-Item 'code/code.lua'
        if ((Test-Path "$folder/code.vlua") -or (Get-Content "$folder/code.lua" -Raw) -notmatch '777') {throw 'Lua roundtrip'}
        Invoke-Item document/main.knegraph
        Invoke-Item document/code.lua
        Set-Text 'code/code.lua' 'local counter = 333'
        'local counter = 999'|Set-Content "$folder/code.lua"
        Invoke-Item code-save
        function Answer([string]$action) {
           "Dialog $action"
           $button=[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty,$action)
           for ($i=0;$i -lt 50;$i++) {
              $modal=[InputDesktop]::FindOwned($p.Id,$hwnd)
              if ($modal -ne 0) {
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
        Answer ok
        $ui=[Windows.Automation.AutomationElement]::FromHandle($hwnd)
        Invoke-Item debug.build
        Answer ok
        if (Test-Path "$folder/engine/build.json") {throw 'Changed WPF profile'}
        "Check file"
        $ui=[Windows.Automation.AutomationElement]::FromHandle($hwnd)
        if ((Get-Content "$folder/code.lua" -Raw).Trim() -ne 'local counter = 999'){throw 'disk conflict'}
        Invoke-Item code-close
        Answer cancel
        $ui=[Windows.Automation.AutomationElement]::FromHandle($hwnd)
        $null=Find-Item 'code/code.lua'
        Invoke-Item code-close
        Answer no
        $ui=[Windows.Automation.AutomationElement]::FromHandle($hwnd)
        Invoke-Item home
        $null=Find-Item 'file.open'
        if (!(Find-Item 'new').Current.IsEnabled){throw 'New project is not connected'}
        Invoke-Item general.settings
        Invoke-Item next
        Invoke-Item next
        Set-Text name "Ирина"
        Invoke-Item next
        # A disabled catalog was only correct before the SDK v2 switch.
        # Verify the real language selector without opening a system file dialog.
        foreach($key in 'addPlugin','createPlugin'){
            if(!(Find-Item $key).Current.IsEnabled){throw "Disabled SDK v2 command $key"}
        }
        Invoke-Item createPlugin
        $modal=[InputDesktop]::FindOwned($p.Id,$hwnd)
        [InputDesktop]::Guard($modal,$p.Id,$false)
        $ui=[Windows.Automation.AutomationElement]::FromHandle($modal)
        foreach($language in '.cs','.lua','.vlua'){
            if(!(Find-Item $language).Current.IsEnabled){throw "Missing template $language"}
        }
        $null=[KNE.Win]::PostMessageW($modal,16,0,0)
        Start-Sleep -Milliseconds 500
        $ui=[Windows.Automation.AutomationElement]::FromHandle($hwnd)
        'SDK v2 catalog, three templates and cancel'
        Invoke-Item save
        if ((Get-Content "$Output/Profile/settings.json" -Raw|ConvertFrom-Json).UserName -ne "Ирина"){throw 'Settings'}
        Invoke-Item back
        $ui=[Windows.Automation.AutomationElement]::FromHandle($hwnd)
        Invoke-Item general.help
        Answer tutorials
        Invoke-Item home
        Invoke-Item new
        $modal=[InputDesktop]::FindOwned($p.Id,$hwnd)
        $ui=[Windows.Automation.AutomationElement]::FromHandle($modal)
        Set-Text name "Новый-$small"
        $ui=[Windows.Automation.AutomationElement]::FromHandle($hwnd)
        Answer ok
        if ($small) {Answer visual}
        Answer continue
        Answer empty
        Answer confirm
        New-Item "$Output/Storage" -ItemType Directory -Force | Out-Null
        [IO.File]::WriteAllText("$Output/Profile/storage.txt","$Output/Storage")
        Answer create
        $ui=[Windows.Automation.AutomationElement]::FromHandle($hwnd)
        $null=Find-Item 'project'
        if (!(Test-Path "$Output/Storage/Новый-$small/project.json")) {throw 'Creation failed'}
        if ((Get-Content "$Output/Storage/Новый-$small/engine/build.json" -Raw|ConvertFrom-Json).build_shell -ne 'lidara'){throw 'Default shell'}
        $entry="$Output/Storage/Новый-$small/game/scenes/main"
        if ($small) {
            if ((Get-Content "$entry.knegraph" -Raw | ConvertFrom-Json).Nodes.Count -ne 2) {throw 'Expected empty graph'}
        } elseif ((Get-Content "$entry.krl" -Raw).Trim() -notmatch '^function main\(\)\s+end$') {throw 'Expected empty KRL'}
        $check=[Diagnostics.ProcessStartInfo]::new((Join-Path (Split-Path $Editor) 'NativePlayer/KNE.Player.Native.exe'))
        $check.ArgumentList.Add('--inspect')
        $check.ArgumentList.Add("$Output/Storage/Новый-$small")
        $check.RedirectStandardError=$true
        $player=[Diagnostics.Process]::Start($check)
        try {
            $errors=$player.StandardError.ReadToEndAsync()
            if (!$player.WaitForExit(15000)) { $player.Kill(); throw 'Player inspection timed out' }
            if ($player.ExitCode) { throw "Player rejected created project · $($errors.Result)" }
        } finally { $player.Dispose() }
        foreach ($command in 'project','scene','translations','import') {
            "Testing $command"
            Invoke-Item $command
            Answer cancel
            $ui=[Windows.Automation.AutomationElement]::FromHandle($hwnd)
        }
        Invoke-Item file.new
        Answer format/1
        Answer cancel
        $ui=[Windows.Automation.AutomationElement]::FromHandle($hwnd)
        Invoke-Item appearance
        $design=[InputDesktop]::FindOwned($p.Id,$hwnd)
        if ($design -eq [IntPtr]::Zero) {throw 'No design window'}
        $ui=[Windows.Automation.AutomationElement]::FromHandle($design)
        $null=Find-Item 'save'
        $null=[KNE.Win]::PostMessageW($design,16,0,0)
        Start-Sleep -Milliseconds 600
        $ui=[Windows.Automation.AutomationElement]::FromHandle($hwnd)
        Invoke-Item navigator
        $null=Find-Item map
        Invoke-Item navigation.files
        Invoke-Item debug.analyze
        $null=Find-Item findings
        if (!(Get-ChildItem "$Output/Storage/Новый-$small/reports/project-analysis-*.txt")){throw 'No report'}
        if ($small -and $env:KNE_TEST_NATIVE_EXPORT -eq '1') {
            . "$PSScriptRoot/NativeExport.ps1"
            Test-EditorExport
        }
        if($p.Modules.ModuleName -match '^(PresentationFramework|PresentationCore|wpfgfx|ICSharpCode\.AvalonEdit|KNE\.Tests)'){throw 'WPF module loaded'}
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

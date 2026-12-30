# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][Alias('Player')][string]$Editor,
    [Parameter(Mandatory)][string]$Output,
    [ValidateSet('OpenGL','Vulkan')][string]$Api='Vulkan',[switch]$IsolatedChild,
    [ValidateSet('Media','Events','Logic','Commands')][string]$Scenario='Media')
$ErrorActionPreference='Stop'
Add-Type -TypeDefinition ([IO.File]::ReadAllText("$PSScriptRoot/../Kne.PlayerProbe/InputDesktop.cs.txt"))
if (!$IsolatedChild) {
    $root=(New-Item -ItemType Directory -Force -Path "$Output/$Api-$([guid]::NewGuid().ToString('N'))").FullName
    # Windows may discard background keyboard messages. Inject Tab only
    # into this instance of the published editor.
    Copy-Item "$PSScriptRoot/AutomationHost.cs.txt" "$root/AutomationHost.cs"
    dotnet build "$root/AutomationHost.cs" -c Release -o "$root/runner" -p:NuGetAudit=false -p:PublishAot=false -p:JsonSerializerIsReflectionEnabledByDefault=true
    if($LASTEXITCODE){throw "Cannot build the SDL input host"}
    if ($Scenario -eq 'Commands') {
        Copy-Item "$PSScriptRoot/ExternalEditor.cs.txt" "$root/ExternalEditor.cs"
        dotnet build "$root/ExternalEditor.cs" -c Release -o "$root/tool" -p:NuGetAudit=false -p:PublishAot=false
        if($LASTEXITCODE){throw 'Cannot build test editor'}
    }
    Set-Content "$root/scenario.txt" $Scenario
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
$Scenario=Get-Content "$Output/scenario.txt"
if ($Scenario -ne 'Media') { . "$PSScriptRoot/Inspector$Scenario.ps1" }
function Test-Workspace([bool]$small){
    $folder=[IO.Path]::Combine($Output,"Проект-$small")
    New-Item $folder -ItemType Directory | Out-Null
    '{"name":"KNE Test","kne_format_version":2}'|Set-Content "$folder/project.json"
    $path="$folder/main.knegraph"
    if ($Scenario -eq 'Media') {
        New-Item "$folder/game" -ItemType Directory | Out-Null
        $png=[Convert]::FromBase64String('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=')
        [IO.File]::WriteAllBytes("$folder/game/герой.png",$png)
        [IO.File]::WriteAllBytes("$Output/outside.png",$png)
        'broken' | Set-Content "$Output/broken.png"
        'not an image' | Set-Content "$folder/game/notes.txt"
        $nodes=@(
            @{Id='start';Kind='Start';X=5;Y=40;Next='hero';Width=180},
            @{Id='hero';Kind='Character';X=222;Y=40;Width=180},
            @{Id='music';Kind='Music';Loop=$true;X=440;Y=40;Width=180},
            @{Id='ui';Kind='ConfigureButton';UiTarget='save';X=5;Y=210;Width=180},
            @{Id='animation';Kind='Animation';Text='pulse';X=222;Y=210;Width=180},
            @{Id='screen';Kind='ShowScreen';X=440;Y=210;Width=180},
            @{Id='dialogue';Kind='ConfigureDialogue';X=650;Y=40;Width=180},
            @{Id='camera';Kind='Camera';X=650;Y=210;Width=180},
            @{Id='audio';Kind='AudioChannel';X=855;Y=40;Width=180},
            @{Id='background';Kind='Background';X=855;Y=210;Width=180}
        )
    } else { $nodes=New-InspectorNodes }
    @{FunctionName='main';Nodes=$nodes}|ConvertTo-Json -Depth 6 | Set-Content $path
    $info=[Diagnostics.ProcessStartInfo]::new("$Output/runner/AutomationHost.exe")
    $info.CreateNoWindow=$true
    $info.RedirectStandardInput=$true
    if ($Scenario -eq 'Commands') {
        $info.Environment['KNE_PROBE_EDITOR']=$Editor
        New-Item "$Output/Profile" -ItemType Directory -Force | Out-Null
        @{EditorPath=(Resolve-Path "$Output/tool/ExternalEditor.exe").Path} | ConvertTo-Json | Set-Content "$Output/Profile/settings.json"
        $info.Environment['KNE_TEST_DIRECTORY']=$folder
    }
    $info.ArgumentList.Add($Editor)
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
        function Find-Field([string]$id) {
           $cond=[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty,$id)
           for($i=0;$i -lt 8;$i++){
            $el=$ui.FindFirst([Windows.Automation.TreeScope]::Descendants,$cond)
            if($el){return $el}
            Start-Sleep -Milliseconds 80
           }
           throw "Missing $id"
        }

        function Invoke-Field([string]$id) {
           if ($id -in 'removeRow','addRow','deleteGroup0'){Show-Field $id $hwnd}
           (Find-Field $id).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
           Start-Sleep -Milliseconds 250
        }
        function Open-GraphFile([string]$file) {
           [InputDesktop]::Guard($hwnd,$p.Id,$false)
           $rect=(Find-Field "file/$file").Current.BoundingRectangle
           $b=[InputDesktop]::Bounds($hwnd)
           $xy=([int]($rect.X+$rect.Width/2)-$b[0]) -bor (([int]($rect.Y+$rect.Height/2)-$b[1]) -shl 16)
           $null=[KNE.Win]::PostMessageW($hwnd,512,0,$xy)
           $null=[KNE.Win]::PostMessageW($hwnd,516,2,$xy)
           $null=[KNE.Win]::PostMessageW($hwnd,517,0,$xy)
           Invoke-Field 'menu/0'
        }
        Open-GraphFile main.knegraph
        Start-Sleep -Milliseconds 700
        $box=(Find-Field canvas).Current.BoundingRectangle
        [InputDesktop]::Click($hwnd,$p.Id,$false,[int]($box.X+300*$dpi),[int]($box.Y+80*$dpi))
        Start-Sleep -Milliseconds 400
        function Set-Text([string]$id,[string]$text) {
           $field=(Find-Field $id).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)
           $field.SetValue($text)
           Start-Sleep -Milliseconds 250
        }
        $inspector=(Find-Field 'inspector/1').Current.BoundingRectangle
        if ([Math]::Abs($inspector.Width/$dpi-210) -gt 1 -or [Math]::Abs(($inspector.Left-$box.Right)/$dpi-8) -gt 1) {throw 'Graph geometry'}
        if (!(Find-Field 'debug.build').Current.IsEnabled) {throw 'Missing release command'}
        function Show-Field([string]$id,[IntPtr]$owner=$hwnd) {
            $r=(Find-Field $id).Current.BoundingRectangle
            # The dock command reduces available height. Reveal options by
            # scrolling the inspector before sending the real pointer click.
            for ($step=0;$step -lt 6 -and $r.IsEmpty -and $owner -eq $hwnd;$step++){
                $x=[int]($inspector.X+60*$dpi)
                $y=[int]($inspector.Y+75*$dpi)
                $null=[KNE.Win]::PostMessageW($hwnd,512,0,(($x-$bounds[0]) -bor (($y-$bounds[1]) -shl 16)))
                $null=[KNE.Win]::PostMessageW($hwnd,522,(-120 -shl 16),($x -bor ($y -shl 16)))
                Start-Sleep -Milliseconds 200
                $r=(Find-Field $id).Current.BoundingRectangle
            }
            if ($r.IsEmpty){throw "Off-screen $id"}
        }
        function Click-Field([string]$id,[IntPtr]$owner=$hwnd) {
            Show-Field $id $owner
            $r=(Find-Field $id).Current.BoundingRectangle
            [InputDesktop]::Click($owner,$p.Id,$false,[int]($r.X+$r.Width/2),[int]($r.Y+$r.Height/2))
            Start-Sleep -Milliseconds 350
        }
        function Select-Block([int]$x,[int]$y) {
            [InputDesktop]::Click($hwnd,$p.Id,$false,[int]($box.X+$x*$dpi),[int]($box.Y+$y*$dpi))
            Start-Sleep -Milliseconds 400
        }
        function Get-ResourceWindow {
            for($i=0;$i -lt 50;$i++){
                $child=[InputDesktop]::FindOwned($p.Id,$hwnd)
                if ($child -eq [IntPtr]::Zero) {Start-Sleep -Milliseconds 100;continue}
                [InputDesktop]::Guard($child,$p.Id,$false)
                if ($small){[InputDesktop]::Minimum($child,640,420)}
                Start-Sleep -Milliseconds 500
                $b=[InputDesktop]::Bounds($child)
                $width=if($small){640}else{820}
                $height=if($small){420}else{540}
                if ([Math]::Abs($b[2]/$dpi-$width) -gt 1 -or [Math]::Abs($b[3]/$dpi-$height) -gt 1){throw "Resource size $b"}
                return $child
            }
            throw 'No resource dialog'
        }
        function Check-Path([string]$expected){
            $field=(Find-Field location).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)
            if ($field.Current.Value -ne $expected){throw "Unexpected folder $($field.Current.Value)"}
        }
        function Check-Refusal([string]$name) {
            # A busy status alone does not prove that the file was rejected.
            for ($i=0;$i -lt 25;$i++) {
                if ((Find-Field open).Current.IsEnabled) {break}
                Start-Sleep -Milliseconds 100
            }
            $field=Find-Field name
            $status=(Find-Field resourceStatus).Current.Name
            if (!$status -or !$field.Current.HasKeyboardFocus -or
                $field.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value -cne $name){
                throw "Expected an editable rejected file name '$name' with an error, got '$status'"
            }
        }

        if ($Scenario -eq 'Media') {
            Invoke-Field browseResource
            $modal=Get-ResourceWindow
            $ui=[Windows.Automation.AutomationElement]::FromHandle($modal)
            "Project resource $($ui.Current.BoundingRectangle)"
            Check-Path $folder
            if ((Find-Field up).Current.IsEnabled){throw 'Project escape'}
            Set-Text name '../outside.png'
            Invoke-Field open
            Check-Refusal '../outside.png'
            Invoke-Field cancel
            $ui=[Windows.Automation.AutomationElement]::FromHandle($hwnd)
            if ((Find-Field path).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value){throw 'Cancelled selection changed the block'}
            Invoke-Field browseResource
            $modal=Get-ResourceWindow
            $ui=[Windows.Automation.AutomationElement]::FromHandle($modal)
            Click-Field 'resource/1/0' $modal
            Invoke-Field open
            Check-Path ([IO.Path]::Combine($folder,'game'))
            if (!(Find-Field 'resource/2/0').Current.Name.Contains('notes.txt') -and !(Find-Field 'resource/2/1').Current.Name.Contains('notes.txt')){throw 'Filtered entry'}
            Set-Text name 'герой.png'
            Invoke-Field open
            $ui=[Windows.Automation.AutomationElement]::FromHandle($hwnd)
            Click-Field position
            Click-Field 'option/2/position'
            "Character selected"
            Select-Block 470 80
            Set-Text path 'game/звук.ogg'
            Click-Field audioLoop
            Click-Field audioChannel
            Click-Field 'option/3/audioChannel'
            "Audio selected"
            Select-Block 250 240
            Set-Text duration '1.25'
            Set-Text amount '45'
            Click-Field animation
            Click-Field 'option/1/animation'
            Select-Block 470 240
            Set-Text path 'Карточка'
            Set-Text screenOpacity '0.7'
            Click-Field screenLayer
            Click-Field 'option/0/screenLayer'
            "Effects selected"
            Select-Block 35 240
            Click-Field uiTarget
            Click-Field 'option/0/uiTarget'
            Set-Text uiWidth '423'
            Click-Field uiWidth
            foreach ($i in 1..13) {
                $p.StandardInput.WriteLine('1 Tab')
                Start-Sleep -Milliseconds 120
            }
            if (!(Find-Field browseTexture).Current.HasKeyboardFocus){throw 'Focus did not reach texture'}
            Invoke-Field browseTexture
            $modal=Get-ResourceWindow
            $ui=[Windows.Automation.AutomationElement]::FromHandle($modal)
            "Texture dialog $($ui.Current.BoundingRectangle)"
            Invoke-Field up
            Check-Path $Output
            Set-Text name 'broken.png'
            Invoke-Field open
            Check-Refusal 'broken.png'
            if (Test-Path "$folder/game/ui"){throw 'Accepted broken image'}
            Set-Text name 'outside.png'
            Invoke-Field open
            Start-Sleep -Milliseconds 600
            $ui=[Windows.Automation.AutomationElement]::FromHandle($hwnd)
            if (!$small) {
                Select-Block 686 80
                Set-Text uiWidth '900'
                Set-Text uiHeight '242'
                Set-Text uiOpacity '0.85'
                Select-Block 686 240
                Set-Text offsetX '-16'
                Set-Text offsetY '38.5'
                Set-Text amount '1.2'
                Select-Block 890 80
                Set-Text amount '2'
                if ((Find-Field amount).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value -ne '2') {throw 'Draft volume'}
                Set-Text amount '0.35'
                Select-Block 890 240
                Set-Text path 'game/фон.png'
                'Dialogue, camera, channel and background edited'
            }
            Invoke-Field code-save
            $n=(Get-Content $path -Raw|ConvertFrom-Json).Nodes
            if ($n[1].Path -cne 'game/герой.png' -or $n[1].Position -ne 'right'){throw "Sprite $($n[1])"}
            if ($n[2].Loop -ne $false -or $n[2].Channel -ne 'ambient' -or $n[2].Path -cne 'game/звук.ogg'){throw "Audio $($n[2])"}
            if ($n[4].Duration -ne 1.25 -or $n[4].Amount -ne 45 -or $n[4].Text -ne 'rotate'){throw "Animation $($n[4])"}
            if ($n[5].ScreenLayer -ne 'main' -or $n[5].Opacity -ne .7 -or $n[5].Path -cne 'Карточка'){throw "Screen $($n[5])"}
            $style=$n[3].Ui
            if ($n[3].UiTarget -ne 'choice' -or $style.Width -ne 423 -or $style.Texture -notmatch '^game/ui/[0-9a-f]{32}\.png$'){throw "Button $style"}
            if ((Get-FileHash "$folder/$($style.Texture)").Hash -ne (Get-FileHash "$Output/outside.png").Hash){throw 'Texture content'}
            if (!$small) {
                if ($n[6].Ui.Width -ne 900 -or $n[6].Ui.Height -ne 242 -or $n[6].Ui.Opacity -ne .85) {throw 'Dialogue style'}
                if ($n[7].Amount -ne 1.2 -or $n[7].OffsetX -ne -16 -or $n[7].OffsetY -ne 38.5) {throw 'Camera'}
                if ($n[8].Amount -ne .35 -or $n[9].Path -cne 'game/фон.png') {throw 'Audio channel or background'}
            }
        } else { Test-Inspector }
        "Graph saved and verified"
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
    & {Test-Workspace $true;Test-Workspace $false} *> "$Output/report.log"
} catch {
    $_ | Out-String >> "$Output/report.log"
    $_.ScriptStackTrace >> "$Output/report.log"
    exit 1
}

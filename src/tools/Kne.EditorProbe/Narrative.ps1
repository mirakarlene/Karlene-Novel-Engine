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
    # Windows may discard background keyboard messages. Inject Tab only
    # into the private SDL queue of the small-window test process.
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
[DllImport("user32")] public static extern bool PostMessageW(IntPtr hwnd,int message,int key,int lparam);'
$null=[InputDesktop]::SetThreadDpiAwarenessContext([IntPtr](-4))
function Test-Workspace([bool]$small){
    $folder="$Output/Проект-$small"
    New-Item $folder -ItemType Directory -Force | Out-Null
    '{"name":"KNE Test","kne_format_version":2}'|Set-Content "$folder/project.json"
    $path="$folder/main.knegraph"
    '{"FunctionName":"main","Nodes":[{"Id":"start","Kind":"Start","X":5,"Y":60,"Next":"say"},{"Id":"say","Kind":"EffectDialogue","X":260,"Y":60,"Text":"Вопрос","Next":"ask"},{"Id":"hero","Kind":"RegisterCharacter","X":460,"Y":500,"Character":{"Id":"mira","Name":"Мира"}},{"Id":"ask","Kind":"TextInput","X":10,"Y":260},{"Id":"pick","Kind":"TimedChoice","X":260,"Y":260,"Options":[{"Text":"Да"},{"Text":"Нет"}]},{"Id":"random","Kind":"RandomBranch","X":520,"Y":260,"Options":[{"Text":"А","Weight":1,"Target":"ask"},{"Text":"Б","Weight":2,"Target":"pick"}]}]}' | Set-Content $path
    if ($small) {
        $info=[Diagnostics.ProcessStartInfo]::new("$Output/runner/AutomationHost.exe")
        $info.CreateNoWindow=$true
        $info.RedirectStandardInput=$true
        $info.ArgumentList.Add($Editor)
    } else {
        $info=[Diagnostics.ProcessStartInfo]::new($Editor)
    }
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
        Invoke-Item chooseSpeaker
        Invoke-Item picker-apply
        "Profile applied"
        Set-Text 'body' "Новая реплика"
        if ($small) {
            $body=(Find-Item body).Current.BoundingRectangle
            [InputDesktop]::Click($hwnd,$p.Id,$false,[int]($body.X+12),[int]($body.Y+12))
            Start-Sleep -Milliseconds 400
            foreach ($key in 'narration','speakerColor','speakerPalette') {
                [InputDesktop]::Guard($hwnd,$p.Id,$false)
                $p.StandardInput.WriteLine('1 Tab')
                Start-Sleep -Milliseconds 450
                $field=(Find-Item $key).Current
                "Tab $key $($field.BoundingRectangle) Focus=$($field.HasKeyboardFocus)"
                if (!$field.HasKeyboardFocus -or $field.IsOffscreen) {throw "Tab did not reveal $key"}
            }
        }
        Invoke-Item speakerPalette
        $frame=(Find-Item picker-frame).Current.BoundingRectangle
        "Color $frame"
        if ($frame.Width/$dpi -lt 301 -or $frame.Right -gt $bounds[0]+$bounds[2]+1 -or $frame.Bottom -gt $bounds[1]+$bounds[3]+1){throw "Picker overflow"}
        Set-Text picker-0 '#224466'
        Invoke-Item picker-cancel
        Invoke-Item speakerPalette
        Set-Text picker-0 '#225588'
        Invoke-Item picker-format
        Invoke-Item picker-format-1
        Invoke-Item picker-apply
        Invoke-Item code-save
        $n=(Get-Content $path -Raw|ConvertFrom-Json).Nodes[1]
        if ($n.SpeakerColorOverride -ne 'rgb(34, 85, 136)' -or $n.SpeakerId -ne 'mira' -or $n.Text -ne 'Новая реплика'){throw "Dialogue $n"}
        "Color and speaker saved"
        function Select-Block([int]$x,[int]$y) {
            [InputDesktop]::Click($hwnd,$p.Id,$false,[int]($box.X+$x*$dpi),[int]($box.Y+$y*$dpi))
            Start-Sleep -Milliseconds 400
        }
        Select-Block 50 280
        Set-Text inputPrompt 'Ваше имя?'
        # A partial invalid number must remain editable without replacing
        # the previous revision on disk. Repair it before saving the tab.
        Set-Text inputLength '0'
        $draft=(Find-Item inputLength).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)
        if ($draft.Current.Value -ne '0' -or (Get-Content $path -Raw|ConvertFrom-Json).Nodes[3].Input.MaximumLength -eq 0) {
            throw 'Invalid length was discarded or committed'
        }
        Set-Text inputLength '42'
        function Click-Field([string]$id) {
            $r=(Find-Item $id).Current.BoundingRectangle
            [InputDesktop]::Click($hwnd,$p.Id,$false,[int]($r.X+$r.Width/2),[int]($r.Y+$r.Height/2))
            Start-Sleep -Milliseconds 400
        }
        Click-Field inputPassword
        Invoke-Item code-save
        $n=(Get-Content $path -Raw|ConvertFrom-Json).Nodes[3].Input
        if ($n.MaximumLength -ne 42 -or !$n.IsPassword -or $n.Prompt -ne 'Ваше имя?'){throw "Input $n"}
        "Input saved"
        Select-Block 300 280
        Set-Text timerSeconds '1.25'
        Set-Text timerDefault '2'
        Click-Field timerDisplay
        Click-Field 'option/1/timerDisplay'
        Invoke-Item code-save
        $n=(Get-Content $path -Raw|ConvertFrom-Json).Nodes[4].ChoiceSettings
        if ($n.Seconds -ne 1.25 -or $n.DefaultOption -ne 2 -or $n.TimerDisplay -ne 'numeric'){throw "Timer $n"}
        "Timer saved"
        Select-Block 553 280
        Set-Text branches "Первая`nВторая`nТретья"
        Set-Text weights "2`n-1`n1.5"
        $draft=(Find-Item weights).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)
        if (!$draft.Current.Value.Contains('-1')){throw 'Invalid weight was discarded'}
        Set-Text weights "2`n0`n1.5"
        Invoke-Item code-save
        $options=(Get-Content $path -Raw|ConvertFrom-Json).Nodes[5].Options
        if ($options.Count -ne 3 -or $options[0].Target -ne 'ask' -or $options[1].Target -ne 'pick' -or
            $options[1].Weight -ne 0 -or $options[2].Weight -ne 1.5 -or $options[2].Text -ne 'Третья'){throw "Branches $options"}
        "Branches saved"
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

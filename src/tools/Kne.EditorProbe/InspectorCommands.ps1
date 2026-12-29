# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

function New-InspectorNodes {
    @{IsVisualLua=$true;Nodes=@(
        @{Id='start';Kind='Start';X=5;Y=40;Width=180;Next='test'}
        @{Id='test';Kind='LuaBlock';Category='lua_flow';X=222;Y=40;Width=180;True='body';Next='tail'
            Lua=@{Operation='if';Code="if true then`n";Close="end`n"}}
        @{Id='body';Kind='LuaBlock';Category='lua_libraries';X=440;Y=40;Width=180
            Lua=@{Operation='print';Code="print('before') -- keep`n"}}
        @{Id='tail';Kind='LuaBlock';Category='lua_raw';X=222;Y=210;Width=180
            Lua=@{Operation='raw';Code="error('must not execute')`n"}}
    )}|ConvertTo-Json -Depth 6|Set-Content "$folder/source.vlua"
    @{IsShader=$true;Nodes=@(
        @{Id='in';Kind='ShaderTexture';X=5;Y=40;Width=180;Shader=@{}}
        @{Id='value';Kind='ShaderFloat';X=222;Y=40;Width=180;Shader=@{}}
        @{Id='out';Kind='ShaderOutput';X=440;Y=40;Width=180;Shader=@{Inputs=@{Color=@{Node='in'}}}}
    )}|ConvertTo-Json -Depth 6|Set-Content "$folder/test.kneshader"
    @(
        @{Id='start';Kind='Start';X=5;Y=40;Width=180;Next='video'}
        @{Id='video';Kind='ShowVideo';X=222;Y=40;Width=180}
        @{Id='shader';Kind='ShaderContainer';X=440;Y=40;Width=180;Shader=@{}}
        @{Id='script';Kind='Script';X=5;Y=210;Width=180}
        @{Id='stamp';Kind='Watermark';X=222;Y=210;Width=180}
        @{Id='module';Kind='CallVisualLua';X=440;Y=210;Width=180;Path='source.vlua'}
        @{Id='remove';Kind='RemoveLayerShaders';X=650;Y=40;Width=180}
        @{Id='list';Kind='FileList';X=650;Y=210;Width=180;Variable='files'}
    )
}

function Test-Inspector {
    function Select-Option([string]$id,[int]$index){
        Click-Field $id
        (Find-Field "option/$index/$id").GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
        Start-Sleep -Milliseconds 250
    }
    function Read-Value([string]$id) {
        (Find-Field $id).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value
    }
    function Wait-Editor {
        for ($i=0;$i -lt 40;$i++) {
            if (Test-Path "$folder/opened.txt") {return Get-Content "$folder/opened.txt" -Raw}
            Start-Sleep -Milliseconds 100
        }
        throw 'External editor was not started'
    }
    Set-Text video_path 'game/video/test.mp4'
    Select-Option video_mode 1
    $p.StandardInput.WriteLine('1 Tab')
    $p.StandardInput.WriteLine('1 Tab')
    Start-Sleep -Milliseconds 400
    if (!(Find-Field video_x).Current.HasKeyboardFocus){throw 'Video coordinate focus'}
    Set-Text video_x '22'
    Select-Option video_mode 0
    Set-Text video_skip_key 'Alt+F4'
    if ((Read-Value video_skip_key) -ne 'Alt+F4'){throw 'Invalid key was lost'}
    Set-Text video_skip_key 'Space'
    Select-Block 250 240
    Select-Option suggest/position 0
    if ((Read-Value position) -ne 'top_left') {throw 'Position suggestion'}
    Set-Text position 'custom'
    Select-Option textType 3
    Set-Text text 'watermark'
    if (!$small) {
        Select-Block 680 80
        Select-Option shaderTarget 4
        Set-Text path 'menu'
        Click-Field suppress
        Select-Block 680 240
        Set-Text result 'entries'
    }
    Select-Block 35 240
    Invoke-Field script
    $modal=Get-ResourceWindow
    $ui=[Windows.Automation.AutomationElement]::FromHandle($modal)
    Check-Path ([IO.Path]::Combine($folder,'game','scripts'))
    if ((Read-Value name) -ne 'script-script.lua') {throw 'Script name'}
    Set-Text name '../../bad.lua'
    Invoke-Field open
    Check-Refusal '../../bad.lua'
    Set-Text name 'script.krl'
    Invoke-Field open
    $opened=Wait-Editor
    if ($opened -ne [IO.Path]::Combine($folder,'game','scripts','script.krl') -or !(Test-Path $opened)){throw "Script path $opened"}
    $ui=[Windows.Automation.AutomationElement]::FromHandle($hwnd)
    $n=(Get-Content "$folder/launch.json" -Raw|ConvertFrom-Json).Nodes
    $v=$n[1].SystemArguments
    if ($v.video_x.Value -ne '22' -or $v.video_mode.Value -ne 'fullscreen' -or $v.video_skip_key.Value -ne 'Space') {throw "Video $v"}
    if ($n[3].Path -ne 'game/scripts/script.krl' -or $n[4].SystemArguments.text.Kind -ne 'variable' -or
        $n[4].SystemArguments.position.Value -ne 'custom') {throw 'System arguments or script'}
    if (!$small -and (!$n[6].SuppressShadersUntilContainer -or $n[6].Target -ne 'screen' -or $n[7].Variable -ne 'entries')){throw 'Removal or list'}
    'System commands and saved script at external launch verified'
    Select-Block 470 80
    Click-Field shaderEnabled
    Invoke-Field browseResource
    $modal=Get-ResourceWindow
    $ui=[Windows.Automation.AutomationElement]::FromHandle($modal)
    Check-Path ([IO.Path]::Combine($folder,'game','shaders'))
    if ((Read-Value name) -ne 'subsystem.kneshader'){throw 'Container name'}
    Invoke-Field open
    Start-Sleep -Milliseconds 800
    $ui=[Windows.Automation.AutomationElement]::FromHandle($hwnd)
    if (!(Get-Content "$folder/game/shaders/subsystem.kneshader" -Raw|ConvertFrom-Json).IsShader){throw 'New shader'}
    Invoke-Field document/main.knegraph
    Invoke-Field code-save
    $n=(Get-Content $path -Raw|ConvertFrom-Json).Nodes
    if ($n[2].Path -ne 'game/shaders/subsystem.kneshader' -or $n[2].Shader.Enabled){throw 'Invocation'}
    Set-Text path 'test.kneshader'
    Invoke-Field code-save
    Invoke-Field browseResource
    $box=(Find-Field canvas).Current.BoundingRectangle
    Select-Block 250 80
    Set-Text shaderName 'threshold'
    Set-Text shader_min '2'
    Set-Text shader_max '5'
    Set-Text shader_x '3.25'
    Select-Block 35 80
    Select-Option shaderTarget 4
    Set-Text shaderScreen 'dialogue'
    Invoke-Field code-save
    $n=(Get-Content "$folder/test.kneshader" -Raw|ConvertFrom-Json).Nodes
    if ($n[1].Shader.Values.x -ne 3.25 -or $n[1].Shader.Values.min -ne 2 -or $n[1].Shader.Values.max -ne 5 -or
        $n[0].Shader.Screen -ne 'dialogue' -or $n[2].Shader.Inputs.Color.Node -ne 'in'){throw 'Shader settings'}
    'Shader container, range and texture verified'
    Invoke-Field document/main.knegraph
    $box=(Find-Field canvas).Current.BoundingRectangle
    foreach ($i in 1..2) {
        [InputDesktop]::Click($hwnd,$p.Id,$false,[int]($box.X+470*$dpi),[int]($box.Y+240*$dpi))
    }
    Start-Sleep -Milliseconds 700
    $box=(Find-Field canvas).Current.BoundingRectangle
    Select-Block 250 80
    Set-Text luaCode 'false'
    Set-Text luaClose "end -- closed`n"
    Select-Block 470 80
    Set-Text luaCode "'"
    Set-Text luaCode "'after'"
    Invoke-Field code-save
    $n=(Get-Content "$folder/source.vlua" -Raw|ConvertFrom-Json).Nodes
    if ($n[1].Lua.Code -notmatch 'if false then' -or $n[1].Lua.Close -notmatch 'closed' -or
        $n[2].Lua.Code -notmatch "print\('after'\) -- keep") {throw 'Lua field boundaries'}
    'Visual Lua fields verified'
    Select-Block 250 80
    Click-Field luaCode
    $p.StandardInput.WriteLine('1 Tab')
    Start-Sleep -Milliseconds 350
    if ((Read-Value luaCode) -notmatch "\t") {throw 'Tab did not insert an indent'}
    $p.StandardInput.WriteLine('1 down 43 64')
    Start-Sleep -Milliseconds 350
    if (!(Find-Field luaClose).Current.HasKeyboardFocus){throw 'Ctrl+Tab'}
    $p.StandardInput.WriteLine('1 down 43 65')
    Start-Sleep -Milliseconds 350
    if (!(Find-Field luaCode).Current.HasKeyboardFocus){throw 'Ctrl+Shift+Tab'}
    Set-Text luaCode 'false'
    Select-Block 250 240
    Invoke-Field externalLua
    for ($i=0;$i -lt 50;$i++) {
        $raw=Wait-Editor
        if ($raw -ne $opened) {break}
        Start-Sleep -Milliseconds 100
    }
    if ($raw -eq $opened) {throw 'No external Lua file'}
    $modal=[InputDesktop]::FindOwned($p.Id,$hwnd)
    $ui=[Windows.Automation.AutomationElement]::FromHandle($modal)
    Invoke-Field ok
    $ui=[Windows.Automation.AutomationElement]::FromHandle($hwnd)
    if ((Test-Path $raw) -or (Read-Value luaCode) -notmatch 'external') {throw 'Import from editor'}
    Invoke-Field code-save
    function Check-Compilation([bool]$success) {
        Invoke-Field code-check
        # IntPtr.Zero is truthy in PowerShell. A progress dialog may also
        # disappear before the report receives its own provider.
        $window=$null
        for ($i=0;$i -lt 150;$i++) {
            $child=[InputDesktop]::FindOwned($p.Id,$hwnd)
            if ($child -ne [IntPtr]::Zero) {
                try {
                    $candidate=[Windows.Automation.AutomationElement]::FromHandle($child)
                    if ($candidate.Current.Name -like 'Проверка Lua*') { $window=$candidate;break }
                } catch [Windows.Automation.ElementNotAvailableException] { }
            }
            Start-Sleep -Milliseconds 100
        }
        if (!$window) {throw 'Missing Lua report'}
        [InputDesktop]::Guard($child,$p.Id,$false)
        if ($small){[InputDesktop]::Minimum($child,400,240)}
        Start-Sleep -Milliseconds 400
        $b=[InputDesktop]::Bounds($child)
        $width=if($small){400}else{650}
        $height=if($small){240}else{360}
        if ([Math]::Abs($b[2]/$dpi-$width) -gt 1 -or [Math]::Abs($b[3]/$dpi-$height) -gt 1){throw "Report size $b"}
        $ui=$window
        $report=(Find-Field 'content/text').Current.Name
        if ($success -and $report -notmatch 'успешно' -or !$success -and $report -notmatch 'analysis:'){throw "Lua report $report"}
        $null=[KNE.Win]::PostMessageW($child,16,0,0)
        Start-Sleep -Milliseconds 400
    }
    Check-Compilation $true
    Set-Text luaCode 'local ='
    Check-Compilation $false
    Invoke-Field code-undo
    Invoke-Field code-save
    'Lua navigation, external import and compilation verified'
}

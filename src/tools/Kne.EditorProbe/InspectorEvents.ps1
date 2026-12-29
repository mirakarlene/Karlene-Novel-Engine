# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

function New-InspectorNodes {
    @(
        @{Id='start';Kind='Start';X=5;Y=40;Next='nested';Width=180},
        @{Id='event';Kind='TriggerCombination';X=222;Y=40;Width=180},
        @{Id='nested';Kind='Subsystem';X=440;Y=40;Width=180},
        @{Id='anchor';Kind='Anchor';Text='A';X=5;Y=210;Width=180},
        @{Id='flow';Kind='SendFlow';X=222;Y=210;Width=180},
        @{Id='zone';Kind='TriggerHotspot';X=440;Y=210;Width=180},
        @{Id='single';Kind='TriggerKey';X=650;Y=40;Width=180},
        @{Id='sequence';Kind='TriggerSequence';X=650;Y=210;Width=180},
        @{Id='button';Kind='TriggerButton';X=855;Y=40;Width=180},
        @{Id='click';Kind='TriggerDoubleClick';X=855;Y=210;Width=180}
    )
}

function Test-Inspector {
    function Key-Event([string]$key) {
        $p.StandardInput.WriteLine("1 $key")
        Start-Sleep -Milliseconds 160
    }
    function Check-Keys([string]$expected) {
        $field=Find-Field triggerKeys
        if ($field.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value -cne $expected) {
            throw "Expected $expected"
        }
    }
    Invoke-Field captureKeys
    if (!(Find-Field 'cancel-trigger').Current.HasKeyboardFocus){throw 'Cancel focus'}
    Key-Event 'down 224'
    Key-Event 'down 22'
    Key-Event 'up 22'
    if ((Find-Field 'trigger-prompt').Current.Name -ne 'Ctrl + S'){throw 'Early release'}
    Key-Event 'up 224'
    Check-Keys 'Ctrl+S'
    if (!(Find-Field captureKeys).Current.HasKeyboardFocus){throw 'Return focus'}
    Invoke-Field captureKeys
    Key-Event 'down 41'
    Invoke-Field cancel-trigger
    Key-Event 'up 41'
    Check-Keys 'Ctrl+S'
    Invoke-Field captureKeys
    Key-Event 'down 41'
    Key-Event 'blur'
    Key-Event 'focus'
    Key-Event 'up 41'
    Check-Keys 'Ctrl+S'
    Invoke-Field captureKeys
    Key-Event 'down 41'
    Key-Event 'up 41'
    Check-Keys 'Escape'
    Click-Field once
    'Chord, release, cancellation, focus loss and Escape verified'
    Select-Block 35 240
    Set-Text anchor 'Возврат'
    Select-Block 250 240
    Click-Field anchorTarget
    Click-Field 'option/0/anchorTarget'
    Select-Block 470 240
    Set-Text zoneX '12.5'
    Set-Text zoneWidth '44'
    if (!$small) {
        Select-Block 686 80
        Invoke-Field captureKeys
        Key-Event 'down 8'
        Check-Keys 'E'
        Key-Event 'up 8'
        Select-Block 686 240
        Set-Text sequence '↑, ←, Esc, B'
        Select-Block 890 80
        Set-Text triggerButton 'custom'
        Click-Field buttonPicker
        (Find-Field 'option/1/buttonPicker').GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
        Start-Sleep -Milliseconds 300
        if ((Find-Field triggerButton).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value -ne 'load'){throw 'Button picker'}
        Select-Block 890 240
        Click-Field mouseButton
        Click-Field 'option/1/mouseButton'
        Set-Text clickInterval '400'
    }
    Select-Block 470 80
    Click-Field waitSubsystem
    Invoke-Field browseResource
    $modal=Get-ResourceWindow
    $ui=[Windows.Automation.AutomationElement]::FromHandle($modal)
    if ((Find-Field name).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value -cne 'subsystem.knegraph') {throw 'Default name'}
    Set-Text name '../no.knegraph'
    Invoke-Field open
    Check-Refusal '../no.knegraph'
    Set-Text name 'Подсистема'
    Invoke-Field open
    Start-Sleep -Milliseconds 800
    $ui=[Windows.Automation.AutomationElement]::FromHandle($hwnd)
    $nested="$folder/Подсистема.knegraph"
    $ends=@((Get-Content $nested -Raw|ConvertFrom-Json).Nodes|Where-Object Kind -eq 'End')
    if (!$ends.Count -or $ends[0].EndAction -ne 'Return'){throw "Expected Return $($ends[0])"}
    $hash=(Get-FileHash $nested).Hash
    Invoke-Field document/main.knegraph
    Invoke-Field code-save
    $n=(Get-Content $path -Raw|ConvertFrom-Json).Nodes
    if ($n[1].Trigger.Keys -ne 'Escape' -or !$n[1].Trigger.Once -or $n[1].Trigger.PSObject.Properties.Name -match '^Resolved'){throw 'Trigger'}
    if ($n[2].Path -cne 'Подсистема.knegraph' -or $n[2].WaitForSubsystem){throw 'Subsystem'}
    if ($n[3].Text -cne 'Возврат' -or $n[4].Target -cne 'anchor'){throw 'Anchor'}
    if ($n[5].Trigger.X -ne 12.5 -or $n[5].Trigger.Width -ne 44){throw 'Hotspot'}
    if (!$small) {
        if ($n[6].Trigger.Keys -ne 'E' -or $n[7].Trigger.Keys -ne 'Up,Left,Escape,B' -or
            $n[8].Trigger.Button -ne 'load' -or $n[9].Trigger.MouseButton -ne 'right' -or $n[9].Trigger.DoubleClickMilliseconds -ne 400) {
            throw 'Single key, sequence, button or double click'
        }
    }
    foreach ($i in 1..2) {
        [InputDesktop]::Click($hwnd,$p.Id,$false,[int]($box.X+470*$dpi),[int]($box.Y+80*$dpi))
    }
    Start-Sleep -Milliseconds 700
    if ((Find-Field function).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value -eq 'main'){throw 'Double click'}
    if ((Get-FileHash $nested).Hash -ne $hash){throw 'Existing graph replaced'}
    Invoke-Field document/main.knegraph
    'Anchor ID, zone and nested graph verified'
}

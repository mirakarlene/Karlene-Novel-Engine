# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Called only from the isolated Native.ps1 child with its generated fixture.
# Use the actual build profile and public UI, with no editor-side test switches.
function Test-EditorExport {
    $project="$Output/Storage/Новый-True"
    $settings="$project/engine/build.json"
    $profile=Get-Content -LiteralPath $settings -Raw | ConvertFrom-Json -AsHashtable
    $profile.release_mode='framework_dependent'
    $profile.release_path="$Output/Release"
    $profile.test_mode='remote_debug'
    $profile.test_path="$Output/Build"
    $profile.game_id=[guid]::NewGuid().ToString('N')
    $profile | ConvertTo-Json -Depth 20 | Set-Content -LiteralPath $settings

    function Assert-NoModal {
        $modal=[InputDesktop]::FindOwned($p.Id,$hwnd)
        if ($modal -eq [IntPtr]::Zero) {return}
        $dlg=[Windows.Automation.AutomationElement]::FromHandle($modal)
        $dlg.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.Condition]::TrueCondition) |
            ForEach-Object {$_.Current.Name}
        throw 'Unexpected build dialog'
    }

    Invoke-Item debug.build
    Answer continue
    $zip="$Output/Release/release-framework_dependent/Новый-True.zip"
    for($i=0;$i -lt 180 -and !(Test-Path -LiteralPath $zip);$i++) {
        Start-Sleep -Seconds 1
        Assert-NoModal
    }
    $archive=[IO.Compression.ZipFile]::OpenRead($zip)
    try {
        foreach ($entry in 'Game.deps.json','Новый-True.exe','project/project.json','project/game/scenes/main.knegraph') {
            if (!$archive.GetEntry($entry)) {throw "Missing $entry"}
        }
        if ($archive.Entries.FullName -match 'PresentationFramework|wpfgfx|AvalonEdit') {throw 'WPF in export'}
        "Release · $zip"
    }finally{$archive.Dispose()}

    $game=$null
    try {
        Invoke-Item debug.run
        $exe=[IO.Path]::GetFullPath("$Output/Build/test-framework_dependent/game/Новый-True.exe")
        for($i=0;$i -lt 180;$i++) {
            Start-Sleep -Seconds 1
            $game=Get-Process -Name 'Новый-True' -ErrorAction SilentlyContinue |
                Where-Object {$_.Path -eq $exe -and [InputDesktop]::Find($_.Id) -ne [IntPtr]::Zero} | Select-Object -First 1
            if ($game) {break}
            Assert-NoModal
        }
        if (!$game) {throw 'No test EXE'}
        $ui=[Windows.Automation.AutomationElement]::FromHandle($hwnd)
        $null=Find-Item debug-pause
        Invoke-Item debug-add
        if ((Find-Item 'debug-point/0').Current.Name -notmatch 'main.knegraph · start') {throw 'No graph breakpoint'}

        $win=[InputDesktop]::Find($game.Id)
        $playerUi=[Windows.Automation.AutomationElement]::FromHandle($win)
        $condition=[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty,'start')
        $start=$playerUi.FindFirst([Windows.Automation.TreeScope]::Descendants,$condition)
        $start.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
        foreach ($state in 'Пауза','Выполнение') {
            if ($state -eq 'Выполнение') {Invoke-Item debug-continue}
            for ($i=0;$i -lt 35;$i++) {
                Start-Sleep -Milliseconds 250
                $status=(Find-Item 'debug-status').Current.Name
                if ($status.StartsWith($state)) {break}
            }
            $status
            if (!$status.StartsWith($state) -or $status -notmatch 'main\.knegraph:\d+ start') {
                throw "Expected $state at start"
            }
        }
    }finally{
        # The path above is an exact match inside this invocation's fresh output.
        if ($game -and !$game.HasExited) {
            $win=[InputDesktop]::Find($game.Id)
            if ($win -ne [IntPtr]::Zero) {$null=[KNE.Win]::PostMessageW($win,16,0,0)}
            if (!$game.WaitForExit(6000)) {$game.Kill($true)}
        }
        if ($game) {$game.Dispose()}
    }
}

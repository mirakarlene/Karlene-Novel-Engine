# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
function Test-Archive([IO.FileInfo]$zip,[string]$expected){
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
        $null=Control body $expected
        if ($player.Modules.ModuleName -match 'PresentationFramework|wpfgfx|AvalonEdit|KNE.Editor'){throw 'Editor in player'}
        $null=[KNE.Win]::PostMessageW($win,16,0,0)
        if(!$player.WaitForExit(8000) -or $player.ExitCode){throw 'Standalone exit'}
        "Standalone OK"
    } finally {
        if(!$player.HasExited){$player.Kill($true)}
        $player.Dispose()
    }
}

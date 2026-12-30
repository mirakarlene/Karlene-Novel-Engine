# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output,[string]$Before,[string]$After,
      [ValidateRange(1,10)][int]$Pairs=5,[switch]$IsolatedChild,[string]$Api)
$ErrorActionPreference='Stop'
Add-Type -TypeDefinition ([IO.File]::ReadAllText("$PSScriptRoot/../Kne.PlayerProbe/InputDesktop.cs.txt"))
if(!$IsolatedChild){
    $dir=(New-Item $Output -ItemType Directory).FullName
    @{base=(Resolve-Path $Before).Path;candidate=(Resolve-Path $After).Path;pairs=$Pairs}|
        ConvertTo-Json|Set-Content "$dir/input.json"
    $exit=[InputDesktop]::Run([Environment]::ProcessPath,$PSCommandPath,$dir,'Auto',
        [System.Management.Automation.Language.NullString]::Value,(120000*$Pairs+60000))
    if($exit){Get-Content "$dir/error.log";throw "Startup measurements failed ($exit)"}
    Get-Content "$dir/start.csv"
    return
}

try{
    [Threading.Thread]::CurrentThread.CurrentCulture=[Globalization.CultureInfo]::InvariantCulture
    Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
    Add-Type -Name Win -Namespace KNE -MemberDefinition '
    [DllImport("user32")] public static extern bool PostMessageW(IntPtr hwnd,int message,int key,int lparam);'
    [void][InputDesktop]::SetThreadDpiAwarenessContext([IntPtr](-4))
    . "$PSScriptRoot/EditorActions.ps1"
    $plan=Get-Content "$Output/input.json" -Raw|ConvertFrom-Json
    $folder="$Output/D"
    Copy-Item -LiteralPath "$PSScriptRoot/../../KNE.Tests/Compatibility/Fixtures/D" -Destination $folder -Recurse
    $file='game\scenes\main.knegraph'
    $original=(Get-FileHash "$folder/$file").Hash
    $condition=[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty,'file/game')
    foreach($pair in 1..$plan.pairs){
        foreach($api in 'Vulkan','OpenGL'){
            $order=if($pair%2){'base','candidate'}else{'candidate','base'}
            foreach($variant in $order){
                # Both launches have a fresh process. Only the local settings
                # directory is reused, the Windows file cache is never flushed.
                foreach($run in 'first','repeat'){
                    $info=[Diagnostics.ProcessStartInfo]::new($plan.$variant)
                    $info.ArgumentList.Add($folder)
                    $info.Environment['KNE_EDITOR_PROFILE']="$Output/profile-$variant-$pair-$api"
                    $info.Environment['KNE_EDITOR_API']=$api
                    $info.UseShellExecute=$false
                    $info.RedirectStandardError=$true
                    $timer=[Diagnostics.Stopwatch]::StartNew()
                    $p=[Diagnostics.Process]::Start($info)
                    try{
                        $errors=$p.StandardError.ReadToEndAsync()
                        $ready=$false
                        do{
                            if($p.HasExited){throw $errors.Result}
                            if($timer.Elapsed.TotalSeconds -gt 15){throw 'Project D did not open'}
                            $hwnd=[InputDesktop]::Find($p.Id)
                            if($hwnd -ne 0){
                                try{
                                    $ui=[Windows.Automation.AutomationElement]::FromHandle($hwnd)
                                    $ready=$null -ne $ui.FindFirst([Windows.Automation.TreeScope]::Descendants,$condition)
                                }catch [Windows.Automation.ElementNotAvailableException]{}
                            }
                            if(!$ready){Start-Sleep -Milliseconds 10}
                        }until($ready)
                        $elapsed=$timer.Elapsed.TotalMilliseconds
                        $p.Refresh()
                        $ws=$p.WorkingSet64
                        $private=$p.PrivateMemorySize64
                        if($pair%2 -eq 0){[InputDesktop]::Minimum($hwnd);Start-Sleep -Milliseconds 250}
                        Open-EditorFile game
                        Open-EditorFile 'game\scenes'
                        Open-EditorFile $file
                        $box=(Find-EditorElement canvas).Current.BoundingRectangle
                        $dpi=[InputDesktop]::GetDpiForWindow($hwnd)/96
                        # Readiness is timed above. Verify the opened document
                        # independently by selecting its first choice in D.
                        [InputDesktop]::Click($hwnd,$p.Id,$false,[int]($box.X+362*$dpi),[int]($box.Y+65*$dpi))
                        $null=Find-EditorElement answer0
                        [void][KNE.Win]::PostMessageW($hwnd,16,0,0)
                        if(!$p.WaitForExit(6000) -or $p.ExitCode){throw 'Unclean exit'}
                        if((Get-FileHash "$folder/$file").Hash -ne $original){throw 'Selection modified the project'}
                        [pscustomobject]@{api=$api;variant=$variant;pair=$pair;run=$run;readyMs=$elapsed;working=$ws;private=$private}|
                            Export-Csv "$Output/start.csv" -NoTypeInformation -Append
                    }finally{
                        if(!$p.HasExited){$p.Kill($true);$p.WaitForExit()}
                        $p.Dispose()
                    }
                }
            }
        }
    }
}catch{
    "$_ $($_.ScriptStackTrace)"|Set-Content "$Output/error.log"
    exit 1
}

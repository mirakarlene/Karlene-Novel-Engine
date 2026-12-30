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
    $exit=[InputDesktop]::Run([Environment]::ProcessPath,$PSCommandPath,$root,$Api,(Resolve-Path $Editor).Path,420000)
    Get-Content -LiteralPath "$root/report.log"
    if(Test-Path "$root/sdk2.tsv"){Get-Content "$root/sdk2.tsv"}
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
. "$PSScriptRoot/EditorActions.ps1"
function Report([string]$message) { Add-Content -LiteralPath "$Output/report.log" -Value $message }
function Wait-Control([string]$id) {
    $cond=[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty,$id)
    for($i=0;$i -lt 200;$i++){
        if($p.HasExited){throw $errors.Result}
        $script:ui=[Windows.Automation.AutomationElement]::FromHandle($hwnd)
        if($ui.FindFirst([Windows.Automation.TreeScope]::Descendants,$cond)){return}
        Start-Sleep -Milliseconds 60
    }
    $null=Find-EditorElement $id
}
try {
    $profile=(New-Item "$Output/profile" -ItemType Directory).FullName
    $sample=[IO.Path]::Combine($Output,'sample')
    $clean=[IO.Path]::Combine($Output,'clean')
    foreach($path in $sample,$clean){
        Copy-Item -LiteralPath "$PSScriptRoot/../../KNE.Tests/Compatibility/Fixtures/C" -Destination $path -Recurse
    }
    Copy-Item -LiteralPath "$PSScriptRoot/../../KNE.Tests/Compatibility/Fixtures/D/game/scenes/main.knegraph" -Destination "$sample/probe.knegraph"
    $null=New-Item "$sample/plugins" -ItemType Directory
    Copy-Item -LiteralPath "$PSScriptRoot/R12Component.cs.txt" -Destination "$sample/plugins/R12.cs"
    Set-Content "$sample/plugins/control.kneplugin.json" @'
{"apiVersion":2,"id":"r12","roles":["Editor"],"source":"plugins/R12.cs","permissions":["ExecuteCode","UserInterface","ReadGraph","EditGraph"],
 "lidaraCoreVersion":"0.5.0.0","contributions":[{"kind":"EditorCommand","id":"probe","title":"R12 command"},{"kind":"EditorTab","id":"custom","title":"R12","view":"Lidara"}]}
'@
    Set-Content "$profile/settings.json" '{"PluginSandboxMode":"trusted","Editor":{"Toasts":false,"BackupMinutes":0,"AutosaveMinutes":0}}'
    ConvertTo-Json -InputObject @(@{Path=$clean;Label='Clean';Time='test';Available=$true}) | Set-Content "$profile/recent.json"
    $hook=(Resolve-Path "$PSScriptRoot/../Kne.EditorRecovery/bin/Release/net11.0/Kne.EditorRecovery.dll").Path
    $info=[Diagnostics.ProcessStartInfo]::new($Editor)
    $info.UseShellExecute=$false
    $info.CreateNoWindow=$true
    $info.RedirectStandardError=$true
    $info.StandardErrorEncoding=[Text.UTF8Encoding]::new($false)
    $info.Environment['KNE_EDITOR_API']=$Api
    $info.Environment['KNE_EDITOR_PROFILE']=$profile
    $info.Environment['KNE_R12_PROBE']=$Output
    $info.Environment['DOTNET_STARTUP_HOOKS']=$hook
    $info.ArgumentList.Add($sample)
    $p=[Diagnostics.Process]::Start($info)
    try {
        Report "$Api PID=$($p.Id)"
        $errors=$p.StandardError.ReadToEndAsync()
        for ($i=0;$i -lt 180;$i++){
            if ($p.HasExited) {throw $errors.Result}
            $hwnd=[InputDesktop]::Find($p.Id)
            if ($hwnd -ne 0) {break}
            Start-Sleep -Milliseconds 80
        }
        [InputDesktop]::Guard($hwnd,$p.Id,$false)
        Confirm-EditorDialog yes
        Wait-Control extensions
        [InputDesktop]::Minimum($hwnd,1100,700)
        for($cycle=1;$cycle -le 10;$cycle++){
            if($cycle -gt 1){
                Invoke-EditorButton home
                Invoke-EditorButton "recent/$sample"
                Wait-Control extensions
            }
            Open-EditorFile 'probe.knegraph'
            Wait-Control canvas
            Invoke-EditorButton extensions
            Invoke-EditorButton 'extension/EditorCommand/probe'
            Invoke-EditorButton 'extension/EditorTab/custom'
            Wait-Control r12-card
            Invoke-EditorButton home
            Invoke-EditorButton "recent/$clean"
            Wait-Control home
            $cond=[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty,'extensions')
            if($ui.FindFirst([Windows.Automation.TreeScope]::Descendants,$cond)){throw 'Extension leaked into clean project'}
            Set-Content "$Output/measure-$cycle" $cycle
            for($i=0;$i -lt 100;$i++){
                if (Test-Path "$Output/measured-$cycle"){break}
                Start-Sleep -Milliseconds 50
            }
            $result=Get-Content "$Output/measured-$cycle"
            Report "cycle=$cycle $result"
            if($result -cne 'ok'){throw 'R12 lifetime failure'}
        }
        [InputDesktop]::Guard($hwnd,$p.Id,$false)
        $null=[KNE.Win]::PostMessageW($hwnd,16,0,0)
        if (!$p.WaitForExit(6000) -or $p.ExitCode) {throw 'Editor did not close normally'}
        Report 'clean exit'
    } finally {
        if (!$p.HasExited) { $p.Kill($true); $p.WaitForExit() }
        $p.Dispose()
    }
} catch {
    Report "$_ $($_.ScriptStackTrace)"
    throw
}

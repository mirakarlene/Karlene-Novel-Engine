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
    $exit=[InputDesktop]::Run([Environment]::ProcessPath,$PSCommandPath,$root,$Api,(Resolve-Path $Editor).Path,90000)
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
. "$PSScriptRoot/EditorActions.ps1"
function Report([string]$message) { Add-Content -LiteralPath "$Output/report.log" -Value $message }
try {
    $project="$Output/project"
    Copy-Item -LiteralPath "$PSScriptRoot/../../KNE.Tests/Compatibility/Fixtures/C" -Destination $project -Recurse
    $plugins=(New-Item -ItemType Directory -Path "$project/plugins").FullName
    foreach($file in 'LuaDemo.kneplugin.json','LuaDemo.lua') {
        Copy-Item -LiteralPath "$PSScriptRoot/../../examples/plugins/$file" -Destination $plugins
    }
    # Consent is restricted to this copy and a throwaway editor profile.
    foreach($route in 'deny','accept','reuse','changed') {
        Report "$Api $route"
        if ($route -eq 'changed') { [IO.File]::AppendAllText("$plugins/LuaDemo.lua"," -- changed") }
        $info=[Diagnostics.ProcessStartInfo]::new($Editor)
        $info.UseShellExecute=$false
        $info.CreateNoWindow=$true
        $info.RedirectStandardError=$true
        $info.Environment['KNE_EDITOR_API']=$Api
        $info.Environment['KNE_EDITOR_PROFILE']="$Output/profile"
        $info.ArgumentList.Add($project)
        $p=[Diagnostics.Process]::Start($info)
        try {
            $errors=$p.StandardError.ReadToEndAsync()
            for ($i=0;$i -lt 150;$i++) {
                if ($p.HasExited) {throw $errors.Result}
                $hwnd=[InputDesktop]::Find($p.Id)
                if ($hwnd -ne 0) { break }
                Start-Sleep -Milliseconds 80
            }
            [InputDesktop]::Guard($hwnd,$p.Id,$false)
            $ui=[Windows.Automation.AutomationElement]::FromHandle($hwnd)
            if ($route -eq 'deny') {
                Confirm-EditorDialog no
                if (Test-Path "$Output/profile/sdk-v2/*.grant") {throw 'Denial was persisted'}
            } else {
                if ($route -ne 'reuse') { Confirm-EditorDialog yes }
                if ($route -eq 'reuse') {
                    [InputDesktop]::Minimum($hwnd,1100,700)
                    Start-Sleep -Milliseconds 250
                }
                # The modal owns the provider until the workspace has
                # published its first frame for the newly opened project.
                for ($i=0;$i -lt 100;$i++) {
                    if ($p.HasExited) {throw $errors.Result}
                    $ui=[Windows.Automation.AutomationElement]::FromHandle($hwnd)
                    $cmd=$ui.FindFirst([Windows.Automation.TreeScope]::Descendants,
                        [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty,'extensions'))
                    if ($cmd) {break}
                    Start-Sleep -Milliseconds 80
                }
                Invoke-EditorButton extensions
                Invoke-EditorButton 'extension/EditorTab/sample.lua.tab'
                Set-Text 'extension/name' 'Лира'
                Invoke-EditorButton 'extension/save'
                if (@(Get-ChildItem "$Output/profile/sdk-v2" -Filter *.grant).Count -ne 1) {throw 'Grant count'}
            }
            [InputDesktop]::Guard($hwnd,$p.Id,$false)
            $null=[KNE.Win]::PostMessageW($hwnd,16,0,0)
            if (!$p.WaitForExit(6000) -or $p.ExitCode) {throw 'Editor did not close normally'}
            Report "passed"
        } finally {
            if (!$p.HasExited) { $p.Kill($true); $p.WaitForExit() }
            $p.Dispose()
        }
    }
} catch {
    Report "$_ $($_.ScriptStackTrace)"
    throw
}

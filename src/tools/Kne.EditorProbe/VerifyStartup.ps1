# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][Alias('Player')][string]$Editor,
    [Parameter(Mandatory)][string]$Output,[string]$Api,[switch]$IsolatedChild)
$ErrorActionPreference='Stop'
[Console]::OutputEncoding=[Text.UTF8Encoding]::new($false)
Add-Type -TypeDefinition ([IO.File]::ReadAllText("$PSScriptRoot/../Kne.PlayerProbe/InputDesktop.cs.txt"))
if(!$IsolatedChild){
    $root=(New-Item $Output -ItemType Directory).FullName
    $code=[InputDesktop]::Run([Environment]::ProcessPath,$PSCommandPath,$root,'Auto',(Resolve-Path $Editor).Path,180000)
    Get-Content "$root/startup.log"
    if($code){throw "Startup probe failed ($code)"}
    return
}

Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type -Name Close -Namespace Probe -MemberDefinition '
[DllImport("user32")] public static extern bool PostMessageW(IntPtr hwnd,int message,int key,int lparam);'
function Test-Startup([string]$case,[string]$mode,[bool]$noVk,[bool]$noGl,[string]$errorPattern){
    $info=[Diagnostics.ProcessStartInfo]::new($Editor)
    $info.UseShellExecute=$false
    $info.RedirectStandardError=$true
    $info.StandardErrorEncoding=[Text.UTF8Encoding]::new($false)
    $info.Environment['KNE_EDITOR_PROFILE']=Join-Path $Output $case
    $info.Environment['KNE_EDITOR_API']=$mode
    # Change loader paths for this child only. Check explicit failure against
    # automatic selection on the same machine, without changing any drivers.
    if($noVk){$info.Environment['SDL_VULKAN_LIBRARY']=Join-Path $Output 'absent-vulkan.dll'}
    if($noGl){$info.Environment['SDL_OPENGL_LIBRARY']=Join-Path $Output 'absent-gl.dll'}
    $p=[Diagnostics.Process]::Start($info)
    try{
        $errors=$p.StandardError.ReadToEndAsync()
        $ready=$false
        $clock=[Diagnostics.Stopwatch]::StartNew()
        $condition=[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty,'general.settings')
        while(!$p.HasExited -and $clock.Elapsed.TotalSeconds -lt 20){
            $window=[InputDesktop]::Find($p.Id)
            if($window -ne [IntPtr]::Zero){
                try{
                    $ui=[Windows.Automation.AutomationElement]::FromHandle($window)
                    if($ui.FindFirst([Windows.Automation.TreeScope]::Descendants,$condition)){$ready=$true;break}
                }catch [Windows.Automation.ElementNotAvailableException] {}
            }
            Start-Sleep -Milliseconds 80
        }
        if($ready){
            [InputDesktop]::Guard($window,$p.Id,$false)
            $modules=@($p.Modules.ModuleName|Sort-Object -Unique)
            Set-Content "$Output/$case.txt" $modules
            if($modules -match '^(PresentationFramework|PresentationCore|wpfgfx|System.Xaml|ICSharpCode\.AvalonEdit|KNE\.Plugins\.Contracts)'){throw "Unexpected dependency $case"}
            $null=[Probe.Close]::PostMessageW($window,16,0,0)
        }
        if(!$p.WaitForExit(6000)){throw "Timeout $case"}
        Set-Content "$Output/$case.stderr" $errors.Result
        if($errorPattern){
            if($ready -or $p.ExitCode -ne 1 -or $errors.Result -notmatch $errorPattern){throw "Expected explicit rejection in $case"}
        }elseif(!$ready -or $p.ExitCode){throw "Missing welcome or unclean exit in $case"}
        Add-Content "$Output/startup.log" "$case ready=$ready exit=$($p.ExitCode)"
    }finally{
        if(!$p.HasExited){$p.Kill($true);$p.WaitForExit()}
        $p.Dispose()
    }
}
try {
    Test-Startup default Auto $false $false ''
    Test-Startup invalid Unknown $false $false 'KNE_EDITOR_API'
    Test-Startup vulkan Vulkan $true $false 'Vulkan'
    Test-Startup fallback Auto $true $false ''
    Test-Startup opengl OpenGL $false $true 'OpenGL|absent-gl'
    Test-Startup unavailable Auto $true $true 'AggregateException'
}catch{
    Add-Content "$Output/startup.log" "$_ $($_.ScriptStackTrace)"
    exit 1
}

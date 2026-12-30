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
    $exit=[InputDesktop]::Run([Environment]::ProcessPath,$PSCommandPath,$root,$Api,(Resolve-Path $Editor).Path,600000)
    Get-Content -LiteralPath "$root/report.log"
    if($exit -ne 0){throw "Editor recovery probe failed ($exit)"}
    return
}

# Never send global input. Restrict posted mouse messages to the SDL window
# created by this invocation, on the desktop owned by InputDesktop.
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type -Name Win -Namespace KNE -MemberDefinition '
[DllImport("user32")] public static extern bool PostMessageW(IntPtr hwnd,int message,int key,int lparam);'
$null=[InputDesktop]::SetThreadDpiAwarenessContext([IntPtr](-4))
try {
    & {
        & $Editor $Api $Output "$PSScriptRoot/../../KNE.Tests/Compatibility/Fixtures" --export
        if ($LASTEXITCODE) {throw "Recovery routes failed: $LASTEXITCODE"}
        $archives=@(Get-ChildItem "$Output/*/Release/release-framework_dependent/*.zip")
        if ($archives.Count -ne 1){throw "Expected exactly one new archive"}
        . "$PSScriptRoot/../Kne.EditorProbe/Archive.ps1"
        Test-Archive $archives[0] 'После сбоя'

        # Re-run the same session in a fresh process without the fault. Each
        # run gets its own project, user profile and unpacked game directory.
        $recovered=(Resolve-Path "$Output/$Api-*/project").Path
        & {
            param($Output)
            & $Editor $Api $Output "$PSScriptRoot/../../KNE.Tests/Compatibility/Fixtures" --baseline
            if ($LASTEXITCODE) {throw "Baseline routes failed: $LASTEXITCODE"}
            $zip=@(Get-ChildItem "$Output/*/Release/release-framework_dependent/*.zip")
            if ($zip.Count -ne 1) {throw 'Expected one baseline release'}
            Test-Archive $zip[0] 'После сбоя'
            $saved=(Resolve-Path "$Output/$Api-*/project").Path
            foreach($key in 'project.json','game/scenes/main.krl','game/scenes/chapter.knegraph','game/copy.png'){
                if((Get-FileHash "$recovered/$key").Hash -ne (Get-FileHash "$saved/$key").Hash){throw "Recovery changed $key"}
            }
            function Read-Layout([string]$root) {
                # New elements have random IDs. Keep their reference topology by
                # assigning a distinct ordinal to each ID in order of appearance.
                $ids=@{}
                $json=Get-Content "$root/engine/screens.json" -Raw
                $json -creplace '"[a-f0-9]{32}"', {
                    if(!$ids.ContainsKey($_.Value)){$ids[$_.Value]=$ids.Count}
                    '"id-'+$ids[$_.Value]+'"'
                }
            }
            if ((Read-Layout $saved) -cne (Read-Layout $recovered)){throw 'Recovery changed layout'}
            'R16 baseline equals recovery'
        } "$Output/baseline"

        # A separate process exhausts the recovery budget. Its two emergency
        # drafts must match memory, leaving both original project files intact.
        & $Editor $Api "$Output/exhausted"
        if ($LASTEXITCODE) {throw "Recovery budget failed: $LASTEXITCODE"}
    } *> "$Output/report.log"
} catch {
    $_ | Out-String >> "$Output/report.log"
    $_.ScriptStackTrace >> "$Output/report.log"
    exit 1
}

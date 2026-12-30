# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output,
    [ValidateSet('Vulkan','OpenGL')][string[]]$Api=@('Vulkan','OpenGL'),
    [string[]]$Probe,[string]$Package="$Output/editor",[switch]$VerifyLogs)

$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$root=(Resolve-Path -LiteralPath $Output).Path
$editor=(Resolve-Path "$Package/KNE.exe").Path
$player=(Resolve-Path "$Package/NativePlayer/KNE.Player.Native.exe").Path
$recovery="$PSScriptRoot/../Kne.EditorRecovery/bin/Release/net11.0/Kne.EditorRecovery.exe"
# Each log must contain the expected number of completed scenarios. A test
# process can return 0 after a filter change without actually running a case.
$checks=[ordered]@{
    Acceptance=@('main','^OK$',2)
    WorkspaceRoutes=@('main','^R03 cancelled ',6)
    Native=@('catalog','^SDK v2 catalog, three templates and cancel$',2)
    Automation=@('auto','^OK$',2)
    Narrative=@('extra','^OK$',2)
    Media=@('extra','^OK$',2)
    Maintenance=@('extra','^OK$',2)
    Accessibility=@('replay','^Retired provider: ElementNotAvailableException$',2)
    ExtensionRoutes=@('replay','^passed$',4)
    VerifyPlayerRoutes=@('replay','^passed ',7)
    ConcurrentPreviews=@('replay','^R04 .+ passed$',3)
    VerifyRoutes=@('paired','^Standalone OK$',2)
    VerifyR12=@('plugins','^cycle=\d+ ok$',10)
}
foreach($selected in $Probe){
    if(!$checks.Contains($selected)){throw "Unknown probe $selected"}
}
foreach($backend in $Api){
    foreach($name in $checks.Keys){
        if($Probe -and $name -notin $Probe){continue}
        $group,$marker,$expected=$checks[$name]
        $parent=Join-Path $root $group
        $dir=Join-Path $parent "$backend-$name"
        $log="$dir.log"
        if(!$VerifyLogs){
            if((Test-Path $dir) -or (Test-Path $log)){throw "Use a fresh output directory for $dir"}
            $null=New-Item $parent -ItemType Directory -Force
            # Run each script in a fresh pwsh. Several probes define their own
            # Win32 bindings and terminate via exit. Each creates a private desktop.
            $argsForTest=switch($name){
                {$_ -in 'VerifyPlayerRoutes','ConcurrentPreviews'} {
                    "$PSScriptRoot/../Kne.PlayerProbe/$name.ps1"; '-Player'; $player
                }
                VerifyRoutes { "$PSScriptRoot/../Kne.EditorRecovery/VerifyRoutes.ps1"; '-Editor'; $recovery }
                default { "$PSScriptRoot/$name.ps1"; '-Editor'; $editor }
            }
            Write-Host "$backend $name"
            & "$PSHOME/pwsh.exe" -NoProfile -File @argsForTest -Api $backend -Output $dir *> $log
            if($LASTEXITCODE){throw "Probe failed ($LASTEXITCODE), see $log"}
        }
        $lines=Get-Content -LiteralPath $log
        if($lines -match '^Exception:|^.*probe failed \(\d+\)'){throw "Failed process in $log"}
        $done=@($lines -match $marker).Count
        if($done -ne $expected){throw "$log expected $expected milestones, found $done"}
        if($name -in 'WorkspaceRoutes','Native','Accessibility' -and @($lines -match '^OK$').Count -ne 2){
            throw "Check both window sizes in $log"
        }
        # A duplicated scenario must not hide an omitted one. Require both
        # directions of the save comparison and the terminal failure separately.
        $required=switch($name){
            WorkspaceRoutes {
                foreach($command in 'code-preview','code-test','code-embed'){
                    if(@($lines -eq "R03 cancelled $command").Count -ne 2){throw "Missing $command cancellation in $log"}
                }
            }
            ExtensionRoutes { 'deny','accept','reuse','changed' | ForEach-Object {"$backend $_"} }
            VerifyPlayerRoutes {
                'frame','graph','scene','editor','large-cancel','large-frame','large-scene' | ForEach-Object {"passed $_"}
            }
            ConcurrentPreviews { 'R04 unsupported screen button rejected by file, node and id (exit 3)' }
            VerifyRoutes {
                if(@($lines -eq 'R05 pipes retired on dismissal, early cancellation, rejected startup and player exit').Count -ne 2){
                    throw "Missing preview teardown checks in $log"
                }
                'R16 loss=True, saved both tabs, reloaded graph'
                'R16 loss=False, saved both tabs, reloaded graph'
                'R16 baseline equals recovery'
                $limit=if($backend -eq 'Vulkan'){3}else{1}
                "${backend}: $limit replacements, two copies, unchanged project"
            }
            VerifyR12 {
                1..10 | ForEach-Object {"cycle=$_ ok"}
                'clean exit'
            }
        }
        foreach($line in $required){
            if($line -notin $lines){throw "Missing '$line' in $log"}
        }
        [pscustomobject]@{API=$backend;Probe=$name;Milestones=$done;SHA256=(Get-FileHash -LiteralPath $log).Hash}
    }
}

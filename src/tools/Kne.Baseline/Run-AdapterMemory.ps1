# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output,[Parameter(Mandatory)][string]$ControlShaders,
    [int[]]$Adapters=@(0,1))
$ErrorActionPreference='Stop'
if ($env:OS -ne 'Windows_NT' -or $env:VK_INSTANCE_LAYERS -or $env:VK_LOADER_LAYERS_ENABLE -or $env:DOTNET_STARTUP_HOOKS) {
    throw 'Use an interactive Windows desktop without forced layers or startup hooks'
}
$dir=(New-Item $Output -ItemType Directory).FullName
$project="$PSScriptRoot/../Kne.GraphicsPrototype/WindowProbe"
dotnet build $project -c Release -p:NuGetAudit=false
if ($LASTEXITCODE) { throw 'Build failed' }
$probe="$project/bin/Release/net11.0/Kne.GraphicsPrototype.WindowProbe.dll"
$previous=$env:KNE_DEVICE_LIFETIME,$env:KNE_ADAPTER_MEMORY
try {
    $env:KNE_DEVICE_LIFETIME='1'
    $env:KNE_ADAPTER_MEMORY='1'
    foreach ($index in $Adapters) {
        # A fresh process prevents any residual from a preceding case from
        # being charged to a different resolution or presentation route.
        foreach ($mode in 'restart','surfaces','reopen','create','show','two','small') {
            $id="$mode-$index"
            $arguments=if ($mode -in 'restart','surfaces','reopen') {
                'recover','vk',$ControlShaders,"$dir/$id",$mode,$index
            } else {
                'chain-memory',$index,$mode,"$dir/$id"
            }
            Write-Output "Running $id"
            try {
                $ErrorActionPreference='Continue'
                dotnet $probe @arguments *> "$dir/$id.log"
            } finally { $ErrorActionPreference='Stop' }
            if ($LASTEXITCODE) { throw "Probe failed in $id" }
        }
    }
} finally {
    $env:KNE_DEVICE_LIFETIME,$env:KNE_ADAPTER_MEMORY=$previous
}
& "$PSScriptRoot/Measure-AdapterMemory.ps1" -Source $dir -Output "$dir/report" -Adapters $Adapters -Archive

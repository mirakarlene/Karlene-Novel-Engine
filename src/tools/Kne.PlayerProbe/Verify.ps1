# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output, [switch]$Gpu)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if (!$IsWindows) { throw 'The SDL player probe requires Windows.' }
# Refuse to mix a new result with assemblies left by an earlier publish.
$root=(New-Item -ItemType Directory -Path $Output).FullName
foreach ($mode in 'false','true') {
    $out=Join-Path $root $mode
    dotnet publish "$PSScriptRoot/Kne.PlayerProbe.csproj" -c Release -r win-x64 --self-contained $mode -o $out
    if ($LASTEXITCODE) { throw "Publish failed for self-contained=$mode" }

    $config=Get-Content "$out/Kne.PlayerProbe.runtimeconfig.json" -Raw | ConvertFrom-Json -AsHashtable
    $frameworks=@(foreach ($key in 'framework','frameworks','includedFrameworks') {
        foreach ($framework in $config.runtimeOptions[$key]) { $framework.name }
    })
    if ($frameworks.Count -ne 1 -or $frameworks[0] -cne 'Microsoft.NETCore.App') {
        throw "Unexpected runtime requirements in $out"
    }
    $deps=Get-Content "$out/Kne.PlayerProbe.deps.json" -Raw
    if ($deps -match 'Microsoft\.WindowsDesktop|AvalonEdit|PresentationFramework|PresentationCore|System\.Windows\.Forms|KNE\.Editor\.') {
        throw "Desktop dependency in $out"
    }
    $runs=@('')
    if ($Gpu) { $runs+='Vulkan','OpenGL' }
    foreach ($api in $runs) {
        # A broken message wake can also block an in-process timeout. Bound
        # the child lifetime from outside, without touching unrelated games.
        $info=[Diagnostics.ProcessStartInfo]::new("$out/Kne.PlayerProbe.exe")
        $info.WorkingDirectory=$out
        $info.UseShellExecute=$false
        $info.CreateNoWindow=$true
        if ($api) { $info.ArgumentList.Add($api) }
        $child=[Diagnostics.Process]::Start($info)
        try {
            if (!$child.WaitForExit(60000)) {
                $child.Kill()
                $child.WaitForExit()
                throw "Timeout for self-contained=$mode $api"
            }
            if ($child.ExitCode) { throw "Probe failed for self-contained=$mode $api, exit $($child.ExitCode)" }
            "Passed self-contained=$mode API=$api"
        } finally { $child.Dispose() }
    }
}

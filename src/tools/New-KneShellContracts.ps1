# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Run after Pair.ps1 -Session on the initial revision. Never update tracked assets during replay.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Pair, [Parameter(Mandatory)][string]$Output)
$ErrorActionPreference = 'Stop'
$revision = '42cfe57f8886c1b3d04a5947860b9938732d8483'
$root = (Resolve-Path $Pair).Path
$machine = Get-Content "$root/machine.json" -Raw | ConvertFrom-Json
if ($machine.builds.before.commit -cne $revision) { throw 'Unexpected reference revision' }
$dir = (New-Item -ItemType Directory -Path $Output).FullName
$source = "$PSScriptRoot/../KNE.Tests/Phase4/Baseline/LegacyShell.cs.txt"
$code = [IO.File]::ReadAllText($source).Replace("`r`n", "`n")
[IO.File]::WriteAllText("$dir/LegacyShell.cs", $code)
$manifest = [ordered]@{
    revision = $revision
    sdk = (dotnet --version)
    source = (Get-FileHash "$dir/LegacyShell.cs").Hash
}
foreach ($hostName in 'KNE','Game') {
    $hostPath = if ($hostName -eq 'KNE') { "$root/before/tree/src/KNE/bin/Release/net11.0-windows" }
                else { "$root/before/opening-1/players/E/release-framework_dependent/game" }
    $hostDll = "$hostPath/$hostName.dll"
    $project = "$dir/$hostName"
    $null = New-Item -ItemType Directory -Path $project
    Copy-Item "$dir/LegacyShell.cs" $project
    $escaped = [Security.SecurityElement]::Escape($hostPath)
    @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net11.0-windows</TargetFramework>
    <UseWPF>true</UseWPF>
    <DebugType>none</DebugType>
    <AssemblyName>LegacyShell$hostName</AssemblyName>
  </PropertyGroup>
  <ItemGroup>
    <Reference Include="$escaped/$hostName.dll" />
    <Reference Include="$escaped/KNE.*.dll" />
  </ItemGroup>
</Project>
"@ | Set-Content "$project/Probe.csproj" -Encoding utf8
    dotnet build "$project/Probe.csproj" -c Release
    if ($LASTEXITCODE) { throw "Probe build failed for $hostName" }
    $binary = "$project/bin/Release/net11.0-windows/LegacyShell$hostName.dll"
    [Convert]::ToBase64String([IO.File]::ReadAllBytes($binary)) | Set-Content "$dir/LegacyShell$hostName.dll.b64" -Encoding ascii
    $manifest[$hostName] = [ordered]@{
        host = [Reflection.AssemblyName]::GetAssemblyName($hostDll).FullName
        hostSha256 = (Get-FileHash $hostDll).Hash
        plugin = [Reflection.AssemblyName]::GetAssemblyName($binary).FullName
        sha256 = (Get-FileHash $binary).Hash
    }
}
$manifest | ConvertTo-Json | Set-Content "$dir/assemblies.json" -Encoding utf8

# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Output,
    [ValidateSet('Full', 'Additional', 'Smoke')] [string] $Series = 'Full'
)

$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath($Output, $PWD.Path)
if (Test-Path -LiteralPath $root) { throw 'Choose a new results directory.' }
if (Get-Process -Name KNE -ErrorAction SilentlyContinue) { throw 'Close KNE before collecting a baseline.' }
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
try {
    if ([Security.Principal.WindowsPrincipal]::new($identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'Run this profile without elevation.'
    }
} finally { $identity.Dispose() }

Push-Location (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
try {
    $revision = git rev-parse HEAD
    if ($LASTEXITCODE) { throw 'Cannot identify the benchmark checkout.' }
    $null = New-Item -ItemType Directory -Path $root
    $os = Get-CimInstance Win32_OperatingSystem
    $machine = [ordered]@{
        revision = $revision
        sdk = dotnet --version
        os = $os.Caption
        version = $os.Version
        cpu = Get-CimInstance Win32_Processor | Select-Object Name, NumberOfCores, NumberOfLogicalProcessors
        controllers = @(Get-CimInstance Win32_VideoController | Select-Object Name, DriverVersion,
            CurrentHorizontalResolution, CurrentVerticalResolution, CurrentRefreshRate)
        power = powercfg /GETACTIVESCHEME
        manifestSha256 = (Get-FileHash KNE.Tests/Compatibility/SHA256SUMS).Hash
    }
    $machine | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath "$root/machine.json" -Encoding utf8
    & "$PSScriptRoot/Build.ps1"
    $driver = Join-Path $PSScriptRoot 'bin/Release/net10.0-windows/Kne.Baseline.exe'
    function Invoke-BaselineSeries([string] $Name, [string] $Inputs, [string] $Hosts, [int] $Pairs, [int] $Seconds) {
        & $driver (Join-Path $root $Name) $Inputs $Hosts $Pairs $Seconds
        if ($LASTEXITCODE) { throw "Failed series $Name" }
    }
    # Never overlap graphics measurements with other launches or export builds.
    if ($Series -eq 'Smoke') {
        Invoke-BaselineSeries smoke Cmotion 'export,vm,scene' 1 3
    } else {
        if ($Series -eq 'Full') {
            Invoke-BaselineSeries main Cmotion 'export,vm,scene' 5 30
            Invoke-BaselineSeries start A 'export,vm' 5 0
            Invoke-BaselineSeries static C 'export,vm,scene,frame' 5 0
        }
        Invoke-BaselineSeries controls 'Clive,Cflat,Cblind' vm 5 5
        Invoke-BaselineSeries scripts B 'export,vm' 5 0
        # E includes C# source. The default editor sandbox rejects include_cs.
        # Exercise it in the same standalone host as the compatibility test.
        Invoke-BaselineSeries plugin E export 5 0
        Invoke-BaselineSeries graph D 'vm,scene' 5 0
    }
    $inputs = @(Get-ChildItem -LiteralPath $root -Directory | Sort-Object Name | ForEach-Object FullName)
    dotnet run --file "$PSScriptRoot/Report.cs" -- $revision "$root/report" @inputs
    if ($LASTEXITCODE) { throw 'Report failed' }
    & "$PSScriptRoot/Verify.ps1" -Report "$root/report" -Series $Series
} finally { Pop-Location }

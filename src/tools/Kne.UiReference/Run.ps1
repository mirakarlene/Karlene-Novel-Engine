# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Windows x64, PowerShell 7. Compiles the probe only inside a fresh archive.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output,[string]$Revision='b64269a',
      [ValidateSet('reference','timing','both','inspect')][string]$Mode='both')
$ErrorActionPreference='Stop'
$root=(New-Item -ItemType Directory -Path $Output).FullName
$repo=(Resolve-Path "$PSScriptRoot/../../..").Path
$sha=git -C $repo rev-parse --verify --end-of-options "$Revision^{commit}"
if ($LASTEXITCODE) { throw 'Unknown revision' }
git -C $repo archive -o "$root/source.zip" $sha src LICENSE LICENSE-EXCEPTION
if ($LASTEXITCODE) { throw 'Cannot export tree' }
[IO.Compression.ZipFile]::ExtractToDirectory("$root/source.zip","$root/tree")
$src="$root/tree/src"
$tests="$src/KNE.Tests"
$probe="$PSScriptRoot/Capture.cs.txt"
$path="$tests/ChoicePresentationTests.cs"
$code=[IO.File]::ReadAllText($path)
$anchor='public sealed class ChoicePresentationTests'
if ([regex]::Matches($code,$anchor).Count -ne 1) { throw 'Choice test helpers changed' }
[IO.File]::WriteAllText($path,$code.Replace($anchor,'public sealed partial class ChoicePresentationTests'))
Copy-Item $probe "$tests/UiCapture.cs"
$env:KNE_UI_DATA="$PSScriptRoot/sample.json"
$env:KNE_TEST_PROFILE='CI'
$env:KNE_GPU_TEST='0'
if ($Mode -eq 'inspect') {
    Copy-Item "$PSScriptRoot/Inspect.cs.txt" "$tests/UiInspect.cs"
    $env:KNE_UI_PWSH=(Get-Process -Id $PID).Path
    $env:KNE_UI_CLIENT="$PSScriptRoot/ReadPeers.ps1"
}
Push-Location $src
try {
    dotnet build KNE.Tests -c Release *> "$root/build.log"
    if ($LASTEXITCODE) { Get-Content "$root/build.log" -Tail 18;throw 'Build' }
    $provenance=[ordered]@{
        schema=1
        revision=$sha
        sdk=dotnet --version
        os=[Environment]::OSVersion.Version.ToString()
        font=(Get-FileHash "$env:WINDIR/Fonts/segoeui.ttf").Hash
        probe=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData(
            [Text.Encoding]::UTF8.GetBytes([IO.File]::ReadAllText($probe).Replace("`r`n","`n"))))
        culture='ru-RU'
        pattern=$false
        animation=$false
        clock='explicit ticks'
    }
    $provenance | ConvertTo-Json | Set-Content "$root/environment.json"
    function Invoke-UiRun([string]$id,[bool]$timed) {
        $env:KNE_UI_TIME=if ($timed) { '1' } else { '0' }
        $env:KNE_UI_RUN="$root/$id"
        dotnet test KNE.Tests -c Release --no-build --filter 'FullyQualifiedName=KNE.Tests.ChoicePresentationTests.RecordUiBaseline' --logger 'console;verbosity=normal' *> "$root/$id.log"
        if ($LASTEXITCODE) { Get-Content "$root/$id.log" -Tail 26;throw $id }
        foreach ($size in 640,1280) {
            $file=if ($timed) { 'samples.csv' } else { 'events.jsonl' }
            if (!(Test-Path "$root/$id/$size/$file")) { throw "Missing $id/$size" }
        }
        Write-Host "$id passed"
    }
    if ($Mode -eq 'inspect') {
        foreach ($id in 'a','b') {
            $env:KNE_UI_RUN=(New-Item -ItemType Directory "$root/$id").FullName
            dotnet test KNE.Tests -c Release --no-build --filter 'FullyQualifiedName=KNE.Tests.ChoicePresentationTests.InspectPlayer|FullyQualifiedName=KNE.Tests.ChoicePresentationTests.InspectGraph' --logger 'console;verbosity=normal' *> "$root/$id.log"
            if ($LASTEXITCODE) { Get-Content "$root/$id.log" -Tail 30;throw $id }
            foreach ($item in '1280/events.jsonl','640/events.jsonl','graph.json') {
                if (!(Test-Path "$root/$id/$item")) { throw "Missing $id/$item" }
            }
            Write-Host "$id passed"
        }
    }
    elseif ($Mode -ne 'timing') { Invoke-UiRun a $false;Invoke-UiRun b $false }
    if ($Mode -notin 'reference','inspect') {
        foreach ($i in 1..5) {
            $pair='a','b'
            if ($i % 2 -eq 0) { [array]::Reverse($pair) }
            foreach ($side in $pair) { Invoke-UiRun "$i-$side" $true }
        }
    }
} finally { Pop-Location }

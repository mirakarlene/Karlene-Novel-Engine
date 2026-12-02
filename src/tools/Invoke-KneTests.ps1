# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

[CmdletBinding()]
param(
    [ValidateSet('CI', 'GPU')]
    [string] $Profile = 'CI',
    [switch] $RestrictedChild
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$Profile = $Profile.ToUpperInvariant()

function Invoke-ProfileTests {
    $env:KNE_TEST_PROFILE = $Profile
    $env:KNE_GPU_TEST = if ($Profile -eq 'GPU') { '1' } else { '0' }

    $source = Split-Path -Parent $PSScriptRoot
    $results = Join-Path $source "TestResults/$Profile"
    $report = Join-Path $results 'KneTests.trx'
    if (Test-Path -LiteralPath $report) { Remove-Item -LiteralPath $report }

    Write-Output "Running KNE tests ($Profile) as a non-administrator."
    dotnet test (Join-Path $source 'KNE.slnx') -c Release --no-build --verbosity normal `
        --logger 'trx;LogFileName=KneTests.trx' --results-directory $results
    if ($LASTEXITCODE -ne 0) { throw "dotnet test failed (exit code $LASTEXITCODE)." }

    # Require a fresh, complete report so an empty test run cannot pass the build.
    [xml] $trx = Get-Content -LiteralPath $report -Raw
    $counts = $trx.TestRun.ResultSummary.Counters
    $cases = @($trx.TestRun.Results.UnitTestResult)
    # VSTest reports xUnit skips on individual results. Its notExecuted summary can be zero.
    $skipped = @($cases | Where-Object outcome -EQ 'NotExecuted').Count
    if ([int] $counts.passed -le 0 -or [int] $counts.failed -ne 0 -or
        [int] $counts.total -ne $cases.Count -or [int] $counts.total -ne ([int] $counts.passed + $skipped)) {
        throw "The $Profile test report is empty or incomplete."
    }
    Write-Output "Passed: $($counts.passed), Failed: $($counts.failed), Skipped: $skipped"
}

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
try {
    $principal = [Security.Principal.WindowsPrincipal]::new($identity)
    $administrator = $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}
finally { $identity.Dispose() }

if ($RestrictedChild) {
    # The native child has a separate console. Preserve all output for the CI log.
    try {
        if ($administrator) { throw 'The test child still has administrator privileges.' }
        Invoke-ProfileTests *> $env:KNE_RESTRICTED_TEST_LOG
    }
    catch {
        $_ | Out-File -LiteralPath $env:KNE_RESTRICTED_TEST_LOG -Append -Encoding utf8
        exit 1
    }
}
elseif ($administrator) {
    if (-not ('StandardUserProcess' -as [type])) {
        Add-Type -Path (Join-Path $PSScriptRoot 'StandardUserProcess.cs')
    }
    $log = [IO.Path]::GetTempFileName()
    $env:KNE_RESTRICTED_TEST_LOG = $log
    try {
        $shell = Join-Path $PSHOME 'pwsh.exe'
        $command = "`"$shell`" -NoLogo -NoProfile -NonInteractive -File `"$PSCommandPath`" -Profile $Profile -RestrictedChild"
        $status = [StandardUserProcess]::Run($shell, $command)
        Get-Content -LiteralPath $log -Encoding utf8
        if ($status -ne 0) { throw ('The standard-user test process failed (exit code 0x{0:X8}).' -f $status) }
        if ((Get-Item -LiteralPath $log).Length -eq 0) { throw 'The test child produced no output.' }
    }
    finally {
        Remove-Item Env:KNE_RESTRICTED_TEST_LOG
        Remove-Item -LiteralPath $log
    }
}
else {
    Invoke-ProfileTests
}

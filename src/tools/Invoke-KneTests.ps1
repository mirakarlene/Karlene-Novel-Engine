# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

[CmdletBinding()]
param(
    [ValidateSet('CI', 'GPU')]
    [string] $Profile = 'CI',
    [string] $LogPath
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
    # Keep the WPF reference suite independent of the product solution. A
    # shared TRX name across projects can overwrite the reference results.
    dotnet test (Join-Path $source 'KNE.slnx') -c Release --no-build --verbosity normal
    if ($LASTEXITCODE -ne 0) { throw "Product tests failed (exit code $LASTEXITCODE)." }
    dotnet test (Join-Path $source 'control/KNE.Control.slnx') -c Release --no-build --verbosity normal `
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

if ($LogPath) {
    # The test account has a separate console. Preserve all output for the CI log.
    try {
        if ($administrator) { throw 'The test account has administrator privileges.' }
        Invoke-ProfileTests *> $LogPath
    }
    catch {
        $_ | Out-File -LiteralPath $LogPath -Append -Encoding utf8
        exit 1
    }
}
elseif ($administrator) {
    if ($env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
        throw 'Run this profile from a PowerShell session without administrator rights.'
    }

    # Hosted Windows runners start elevated. A dedicated account gives WPF and
    # plugin workers a normal Windows logon, with write access to this checkout.
    $workspace = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
    $reportDirectory = New-Item -ItemType Directory -Force -Path (Join-Path $PSScriptRoot "../TestResults/$Profile")
    $log = Join-Path $reportDirectory.FullName 'test-output.log'
    if (Test-Path -LiteralPath $log) { Remove-Item -LiteralPath $log }

    $name = 'kne-ci-' + [guid]::NewGuid().ToString('N').Substring(0, 12)
    $password = ConvertTo-SecureString ("aA1!" + [guid]::NewGuid().ToString('N')) -AsPlainText -Force
    $account = New-LocalUser -Name $name -Password $password -Description 'Temporary KNE Actions test account'
    $sid = '*' + $account.SID.Value
    try {
        Add-LocalGroupMember -SID 'S-1-5-32-545' -Member $account
        icacls.exe $workspace /grant "${sid}:(OI)(CI)M" /Q
        if ($LASTEXITCODE -ne 0) { throw 'Could not grant the test account access to the checkout.' }

        # Leave ProcessStartInfo.Environment untouched. Windows then loads the
        # test user's environment and profile instead of inheriting runneradmin's paths.
        $startInfo = [System.Diagnostics.ProcessStartInfo]::new()
        $startInfo.FileName = Join-Path $PSHOME 'pwsh.exe'
        $startInfo.WorkingDirectory = Split-Path -Parent $PSScriptRoot
        $startInfo.UseShellExecute = $false
        $startInfo.Domain = '.'
        $startInfo.UserName = $name
        $startInfo.Password = $password
        $startInfo.LoadUserProfile = $true
        $startInfo.WindowStyle = [System.Diagnostics.ProcessWindowStyle]::Hidden
        foreach ($argument in '-NoLogo', '-NoProfile', '-NonInteractive', '-File', $PSCommandPath,
            '-Profile', $Profile, '-LogPath', $log) {
            $startInfo.ArgumentList.Add($argument)
        }
        $process = [System.Diagnostics.Process]::Start($startInfo)
        try {
            $process.WaitForExit()
            if (Test-Path -LiteralPath $log) { Get-Content -LiteralPath $log -Encoding utf8 }
            if ($process.ExitCode -ne 0) {
                throw ('The standard-user test process failed (exit code 0x{0:X8}).' -f $process.ExitCode)
            }
            if (!(Test-Path -LiteralPath $log)) { throw 'The test process produced no output.' }
        }
        finally { $process.Dispose() }
    }
    finally {
        icacls.exe $workspace /remove:g $sid /Q
        Remove-LocalUser -SID $account.SID
        $password.Dispose()
    }
}
else {
    Invoke-ProfileTests
}

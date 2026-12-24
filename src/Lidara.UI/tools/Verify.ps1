# SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
# SPDX-License-Identifier: MIT

#Requires -Version 7.4
[CmdletBinding()]
param([string]$Report, [switch]$CompareCheckout, [string]$TestSource='https://api.nuget.org/v3/index.json')
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
. "$PSScriptRoot/Boundary.ps1"
. "$PSScriptRoot/Negative.ps1"

$source=(Resolve-Path "$PSScriptRoot/..").Path
if ($Report) {
    $Report=[IO.Path]::GetFullPath($Report,$PWD.Path)
    if (Test-Path -LiteralPath $Report) { throw 'Choose a new report file.' }
}
$work=[IO.Directory]::CreateTempSubdirectory('ui-check-').FullName
Write-Host "Temporary workspace: $work"
$tree="$work/tree"
$sample="$work/sample"
$feed="$sample/feed"
$app="$work/app"
$original=@{}
foreach ($key in 'NUGET_PACKAGES','NUGET_HTTP_CACHE_PATH','DOTNET_CLI_HOME','DOTNET_GENERATE_ASPNET_CERTIFICATE') {
    $original[$key]=[Environment]::GetEnvironmentVariable($key)
}

function Copy-Inputs([string]$from,[string]$to) {
    [void][IO.Directory]::CreateDirectory($to)
    foreach ($entry in Get-ChildItem -LiteralPath $from -Force) {
        if ($entry.Name -in 'bin','obj','artifacts','TestResults','feed','.git','.vs','.idea') { continue }
        if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Linked input $entry" }
        if ($entry.PSIsContainer) { Copy-Inputs $entry.FullName "$to/$($entry.Name)" }
        else { Copy-Item -LiteralPath $entry.FullName -Destination $to }
    }
}

Push-Location $source
try {
    if (Test-Within $source $work) { throw 'Choose a temporary directory outside the solution.' }
    if ($CompareCheckout) { $checkout=Get-CoreGraph $source $work }
    Copy-Inputs $source $tree
    Copy-Inputs "$tree/samples/Minimal" $sample
    Copy-Item "$tree/global.json" $work
    Set-Location $tree
    $env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
    $env:DOTNET_CLI_HOME="$work/home"
    $env:NUGET_PACKAGES="$work/cache"
    $env:NUGET_HTTP_CACHE_PATH="$work/http"
    # All restores use explicit sources. The consumer has no upstream feed,
    # even when the machine has additional sources or fallback folders.
    Set-Content "$work/NuGet.Config" '<configuration><packageSources><clear/></packageSources><fallbackPackageFolders><clear/></fallbackPackageFolders></configuration>'
    $sdk=dotnet --version
    dotnet restore Lidara.UI.slnx --locked-mode --source $TestSource --configfile "$work/NuGet.Config"
    dotnet build Lidara.UI.slnx -c Release --no-restore
    dotnet test Lidara.UI.slnx -c Release --no-build --logger 'trx;LogFileName=ui.trx' --results-directory $work
    $tests=([xml](Get-Content "$work/ui.trx" -Raw)).TestRun.Results.UnitTestResult
    if ($tests.Count -lt 20 -or @($tests | Where-Object outcome -ne 'Passed').Count) { throw 'Incomplete tests' }
    $graph=Get-CoreGraph $tree $work
    if ($CompareCheckout -and ($checkout | ConvertTo-Json -Compress) -cne ($graph | ConvertTo-Json -Compress)) {
        throw 'Resolved references, imports or SDK differ between the two trees.'
    }
    $project='src/Lidara.UI.Core/Lidara.UI.Core.csproj'
    [void][IO.Directory]::CreateDirectory($feed)
    Set-Location $sample
    # The first restore must fail for this exact id on an empty feed.
    $env:NUGET_PACKAGES="$sample/obj/packages"
    Assert-Rejection 'NU1101' {
        Invoke-NegativeDotnet @('restore','Minimal.csproj','--configfile',"$work/NuGet.Config")
    }
    Set-Location $tree
    $env:NUGET_PACKAGES="$work/cache"
    dotnet pack $project -c Release --no-build -o $feed
    $package="$feed/Lidara.UI.Core.0.2.0-local.nupkg"
    Assert-CorePackage $package $tree
    $hash=(Get-FileHash $package).Hash
    Set-Location $sample
    $env:NUGET_PACKAGES="$sample/obj/packages"
    dotnet restore Minimal.csproj --configfile "$work/NuGet.Config"
    Assert-Consumer $sample $package
    dotnet publish Minimal.csproj -c Release --no-restore -o $app
    $expected='Minimal.dll','Lidara.UI.Core.dll','Minimal.deps.json','Minimal.runtimeconfig.json','Minimal.pdb','LICENSE'
    if ((Compare-Object $expected (Get-ChildItem $app -Name)) -or
        (Get-FileHash "$app/LICENSE").Hash -ne (Get-FileHash "$tree/LICENSE").Hash -or
        (Get-FileHash "$app/Lidara.UI.Core.dll").Hash -ne (Get-FileHash "$tree/src/Lidara.UI.Core/bin/Release/net11.0/Lidara.UI.Core.dll").Hash) {
        throw 'Unexpected published files'
    }

    Set-Location $work
    $env:NUGET_PACKAGES="$work/cache"
    Test-NegativeFixtures $tree $work $package
    # Unlink all build locations from the paths recorded by restore.
    # Run a fresh process with only the published files and the runtime.
    foreach ($dir in 'tree','sample','cache') { Rename-Item -LiteralPath "$work/$dir" -NewName "$dir.saved" }
    Set-Location $app
    $message=dotnet Minimal.dll
    if ($message -cne 'Lidara.UI.Core: frame 1, reorder, idle, document replaced, disposed') { throw "Unexpected output $message" }
    Write-Host $message
    if ($Report) {
        [ordered]@{
            sdk=$sdk; compared=[bool]$CompareCheckout; tests=$tests.Count; core=$graph
            package='Lidara.UI.Core/0.2.0-local'; sha256=$hash; published=$expected
            rejected=@('NU1101','UI7101','UI7102','UI7103','UI7104','UI7105','UI7106','UI7107','UI7108')
            output=$message
        } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $Report
    }
} finally {
    Pop-Location
    foreach ($key in $original.Keys) { [Environment]::SetEnvironmentVariable($key,$original[$key]) }
    # Only the fresh, direct child of the system temp directory belongs to this run.
    $resolved=(Resolve-Path -LiteralPath $work).Path
    if ($resolved -eq $work -and [IO.Path]::GetFileName($work).StartsWith('ui-check-') -and
        [IO.Path]::GetRelativePath([IO.Path]::GetTempPath(),$resolved) -eq [IO.Path]::GetFileName($work)) {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}

# SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
# SPDX-License-Identifier: MIT

#Requires -Version 7.4
[CmdletBinding()]
param([string]$Report, [switch]$CompareCheckout, [switch]$WindowsProbe, [string]$TestSource='https://api.nuget.org/v3/index.json')
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
. "$PSScriptRoot/Boundary.ps1"
. "$PSScriptRoot/Negative.ps1"
. "$PSScriptRoot/Controls.ps1"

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
    if ($CompareCheckout) { $checkout=Get-UiGraph $source $work; $checkoutSkia=Get-UiGraph $source $work -Skia; $checkoutWindows=Get-UiGraph $source $work -Windows }
    if ($CompareCheckout) { $checkoutControls=Get-UiGraph $source $work -Controls }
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
    $tests=@()
    foreach ($suite in 'Core','Skia','Controls') {
        dotnet test "tests/Lidara.UI.$suite.Tests" -c Release --no-build --logger "trx;LogFileName=$suite.trx" --results-directory $work
        $run=([xml](Get-Content "$work/$suite.trx" -Raw)).TestRun.Results.UnitTestResult
        $minimum=@{ Core=37; Skia=17; Controls=15 }[$suite]
        if ($run.Count -lt $minimum -or @($run | Where-Object outcome -ne 'Passed').Count) { throw "Incomplete $suite tests" }
        $tests+=$run
    }
    $controlsGraph=Get-UiGraph $tree $work -Controls
    if ($CompareCheckout -and ($checkoutControls | ConvertTo-Json -Compress) -cne ($controlsGraph | ConvertTo-Json -Compress)) {
        throw 'Controls graph differs between the two trees.'
    }
    $windowsGraph=Get-UiGraph $tree $work -Windows
    if ($CompareCheckout -and ($checkoutWindows | ConvertTo-Json -Compress) -cne ($windowsGraph | ConvertTo-Json -Compress)) {
        throw 'Windows graph differs between the two trees.'
    }
    $skiaGraph=Get-UiGraph $tree $work -Skia
    if ($CompareCheckout -and ($checkoutSkia | ConvertTo-Json -Compress) -cne ($skiaGraph | ConvertTo-Json -Compress)) {
        throw 'Skia graph differs between the two trees.'
    }
    $graph=Get-UiGraph $tree $work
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
    $package="$feed/Lidara.UI.Core.0.5.0-local.nupkg"
    Assert-UiPackage $package $tree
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

    # Restrict the second consumer to a new offline feed. The only external
    # archives admitted here were already restored from the locked test graph.
    $client="$work/skia-client"
    $skiaFeed="$client/feed"
    $skiaApp="$work/skia-app"
    Copy-Inputs "$tree/samples/Skia" $client
    [void][IO.Directory]::CreateDirectory($skiaFeed)
    Copy-Item $package $skiaFeed
    foreach ($id in 'skiasharp','skiasharp.nativeassets.win32','skiasharp.nativeassets.macos') {
        Copy-Item "$work/cache/$id/3.119.4/$id.3.119.4.nupkg" $skiaFeed
    }
    foreach ($id in 'harfbuzzsharp','harfbuzzsharp.nativeassets.win32','harfbuzzsharp.nativeassets.macos') {
        Copy-Item "$work/cache/$id/8.3.1.3/$id.8.3.1.3.nupkg" $skiaFeed
    }
    Set-Location $client
    $env:NUGET_PACKAGES="$client/obj/packages"
    Assert-Rejection 'NU1101' {
        Invoke-NegativeDotnet @('restore','Skia.csproj','--configfile',"$work/NuGet.Config")
    }
    Set-Location $tree
    $env:NUGET_PACKAGES="$work/cache"
    dotnet pack src/Lidara.UI.Skia/Lidara.UI.Skia.csproj -c Release --no-build -o $skiaFeed
    $adapter="$skiaFeed/Lidara.UI.Skia.0.5.0-local.nupkg"
    Assert-UiPackage $adapter $tree -Skia
    $adapterHash=(Get-FileHash $adapter).Hash
    Set-Location $client
    $env:NUGET_PACKAGES="$client/obj/packages"
    dotnet restore Skia.csproj --configfile "$work/NuGet.Config"
    $resolved=Get-Content "$client/obj/project.assets.json" -Raw | ConvertFrom-Json -AsHashtable
    $packages='Lidara.UI.Core/0.5.0-local','Lidara.UI.Skia/0.5.0-local','SkiaSharp/3.119.4',
        'SkiaSharp.NativeAssets.Win32/3.119.4','SkiaSharp.NativeAssets.macOS/3.119.4',
        'HarfBuzzSharp/8.3.1.3','HarfBuzzSharp.NativeAssets.Win32/8.3.1.3','HarfBuzzSharp.NativeAssets.macOS/8.3.1.3'
    if ((Compare-Object $packages @($resolved.libraries.Keys)) -or
        (Compare-Object $packages @($resolved.targets['net11.0'].Keys)) -or
        $resolved.project.restore.frameworks['net11.0'].projectReferences.Count -or
        $resolved.project.restore.sources.Count -ne 1 -or
        [IO.Path]::GetRelativePath($client,@($resolved.project.restore.sources.Keys)[0]) -ne 'feed') {
        throw 'Unexpected Skia consumer graph'
    }
    foreach ($name in $packages) {
        $lib=$resolved.libraries[$name]
        $file=$name.Replace('/','.').ToLowerInvariant()+'.nupkg'
        $restored=Join-Path $resolved.project.restore.packagesPath $lib.path $file
        if ($lib.type -ne 'package' -or !(Test-Within "$client/obj" $restored) -or
            (Get-FileHash $restored).Hash -ne (Get-FileHash "$skiaFeed/$file").Hash) {
            throw "Unexpected archive for $name"
        }
    }
    dotnet publish Skia.csproj -c Release --no-restore -o $skiaApp
    $skiaFiles='Skia.dll','Lidara.UI.Core.dll','Lidara.UI.Skia.dll','SkiaSharp.dll','HarfBuzzSharp.dll','HarfBuzzSharp.LICENSE.txt','HarfBuzzSharp.THIRD-PARTY-NOTICES.txt','Skia.deps.json',
        'Skia.runtimeconfig.json','Skia.pdb','LICENSE','runtimes','SkiaSharp.LICENSE.txt','SkiaSharp.THIRD-PARTY-NOTICES.txt'
    if ((Compare-Object $skiaFiles (Get-ChildItem $skiaApp -Name)) -or
        (Get-FileHash "$skiaApp/LICENSE").Hash -ne (Get-FileHash "$tree/LICENSE").Hash) {
        throw 'Unexpected Skia output'
    }
    foreach ($name in 'Lidara.UI.Core','Lidara.UI.Skia') {
        if ((Get-FileHash "$skiaApp/$name.dll").Hash -ne
            (Get-FileHash "$tree/src/$name/bin/Release/net11.0/$name.dll").Hash) { throw "Wrong $name" }
    }
    foreach ($native in 'win32','macos') {
        $base="$client/obj/packages/skiasharp.nativeassets.$native/3.119.4"
        foreach ($notice in 'LICENSE.txt','THIRD-PARTY-NOTICES.txt') {
            if ((Get-FileHash "$client/obj/packages/harfbuzzsharp.nativeassets.$native/8.3.1.3/$notice").Hash -ne
                (Get-FileHash "$skiaApp/HarfBuzzSharp.$notice").Hash) { throw "Incorrect HarfBuzz notice for $native" }
            if ((Get-FileHash "$base/$notice").Hash -ne (Get-FileHash "$skiaApp/SkiaSharp.$notice").Hash) {
                throw "Incorrect notice for $native"
            }
        }
    }
    foreach ($asset in Get-ChildItem "$skiaApp/runtimes" -File -Recurse) {
        if ($asset.Name -notin 'libSkiaSharp.dll','libSkiaSharp.dylib','libSkiaSharp.pdb','libHarfBuzzSharp.dll','libHarfBuzzSharp.dylib','libHarfBuzzSharp.pdb') {
            throw "Unknown runtime asset $asset"
        }
    }

    # Rebuild the same two-process probe as a clean consumer of all three
    # packages. Its normal project references are absent from this copy.
    $winClient="$work/windows-client"
    $winApp="$work/windows-app"
    [void][IO.Directory]::CreateDirectory($winClient)
    Copy-Item "$tree/tests/Lidara.UI.WindowsProbe/Probe.cs" $winClient
    $probeProject="$winClient/Probe.csproj"
    [xml]$xml=Get-Content "$tree/tests/Lidara.UI.WindowsProbe/Lidara.UI.WindowsProbe.csproj" -Raw
    foreach ($ref in @($xml.SelectNodes('//ProjectReference'))) {
        $pkg=$xml.CreateElement('PackageReference')
        $pkg.SetAttribute('Include',[IO.Path]::GetFileNameWithoutExtension($ref.Include))
        $pkg.SetAttribute('Version','[0.5.0-local]')
        [void]$ref.ParentNode.ReplaceChild($pkg,$ref)
    }
    foreach ($name in 'Nullable','ImplicitUsings') {
        $setting=$xml.CreateElement($name)
        $setting.InnerText='enable'
        [void]$xml.Project.PropertyGroup.AppendChild($setting)
    }
    $xml.Save($probeProject)
    $env:NUGET_PACKAGES="$winClient/cache"
    Assert-Rejection 'NU1101' {
        Invoke-NegativeDotnet @('restore',$probeProject,'--source',$skiaFeed,'--configfile',"$work/NuGet.Config")
    }
    Set-Location $tree
    $env:NUGET_PACKAGES="$work/cache"
    dotnet pack src/Lidara.UI.Platform.Windows -c Release --no-build -o $skiaFeed
    $platform="$skiaFeed/Lidara.UI.Platform.Windows.0.5.0-local.nupkg"
    Assert-UiPackage $platform $tree -Windows
    $platformHash=(Get-FileHash $platform).Hash
    $env:NUGET_PACKAGES="$winClient/cache"
    dotnet restore $probeProject --source $skiaFeed --configfile "$work/NuGet.Config"
    $winAssets=Get-Content "$winClient/obj/project.assets.json" -Raw | ConvertFrom-Json -AsHashtable
    if (Compare-Object ($packages+'Lidara.UI.Platform.Windows/0.5.0-local') @($winAssets.libraries.Keys)) {
        throw 'Unexpected probe dependencies'
    }
    foreach ($lib in $winAssets.libraries.Values) {
        $file=$lib.path.Replace('/','.')+'.nupkg'
        if ($lib.type -ne 'package' -or
            (Get-FileHash "$winClient/cache/$($lib.path)/$file").Hash -ne (Get-FileHash "$skiaFeed/$file").Hash) {
            throw "Incorrect Windows restore for $file"
        }
    }
    dotnet publish $probeProject -c Release --no-restore -o $winApp
    Copy-Item "$skiaApp/LICENSE","$skiaApp/*.txt" $winApp
    if ((Get-FileHash "$winApp/Lidara.UI.Platform.Windows.dll").Hash -ne
        (Get-FileHash "$tree/src/Lidara.UI.Platform.Windows/bin/Release/net11.0-windows/Lidara.UI.Platform.Windows.dll").Hash) {
        throw 'Unexpected Windows output'
    }

    $controls=Publish-ControlsSample $tree $work $skiaFeed $skiaApp ($packages+'Lidara.UI.Platform.Windows/0.5.0-local')
    Set-Location $work
    $env:NUGET_PACKAGES="$work/cache"
    Test-NegativeFixtures $tree $work $package
    # Unlink all build locations from the paths recorded by restore.
    # Run a fresh process with only the published files and the runtime.
    foreach ($dir in 'tree','sample','skia-client','windows-client','controls-client','cache') { Rename-Item -LiteralPath "$work/$dir" -NewName "$dir.saved" }
    if ($WindowsProbe) {
        Set-Location $winApp
        dotnet Probe.dll
        Set-Location "$work/controls-app"
        # The source and NuGet caches have already been moved away. Start
        # each sample in its own process, preserving the first launch too.
        $controls.starts = @(foreach ($i in 1..5) {
            $start=[Diagnostics.Stopwatch]::GetTimestamp()
            $sampleData=dotnet Controls.dll --measure-ready | ConvertFrom-Json
            if ($sampleData.ready -le $start -or $sampleData.WorkingSet64 -le 0) { throw 'Missing readiness data' }
            [ordered]@{ run=$i; ms=($sampleData.ready-$start)*1000.0/[Diagnostics.Stopwatch]::Frequency
                workingSet=$sampleData.WorkingSet64; privateBytes=$sampleData.PrivateMemorySize64
                handles=$sampleData.HandleCount }
        })
        dotnet Controls.dll --check
    }
    Set-Location $skiaApp
    $render=dotnet Skia.dll
    if ($render -cne 'Lidara.UI.Skia: 4 surfaces, geometry and pixels verified') { throw "Unexpected output $render" }
    Write-Host $render
    Set-Location $app
    $message=dotnet Minimal.dll
    if ($message -cne 'Lidara.UI.Core: frame 1, reorder, idle, document replaced, disposed') { throw "Unexpected output $message" }
    Write-Host $message
    if ($Report) {
        [ordered]@{
            sdk=$sdk; compared=[bool]$CompareCheckout; tests=$tests.Count; core=$graph
            package='Lidara.UI.Core/0.5.0-local'; sha256=$hash; published=$expected
            rejected=@('NU1101','UI7101','UI7102','UI7103','UI7104','UI7105','UI7106','UI7107','UI7108')
            output=$message
            controls=[ordered]@{ graph=$controlsGraph; sample=$controls; executed=[bool]$WindowsProbe }
            windows=[ordered]@{ graph=$windowsGraph; sha256=$platformHash; executed=[bool]$WindowsProbe; missing='NU1101' }
            skia=[ordered]@{ graph=$skiaGraph; package=$packages[1]; sha256=$adapterHash; published=$skiaFiles; output=$render; missing='NU1101' }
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

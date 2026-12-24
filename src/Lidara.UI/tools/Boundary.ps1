# SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
# SPDX-License-Identifier: MIT

# The Core project currently needs only the base runtime.
# Audit the evaluated graph, including implicit SDK items and generated imports.
function Get-UiGraph([string]$tree, [string]$scratch,[switch]$Skia,[switch]$Windows,[switch]$Controls) {
    $id=if ($Windows) { "Lidara.UI.Platform.Windows" } elseif ($Skia) { "Lidara.UI.Skia" } elseif ($Controls) { "Lidara.UI.Controls" } else { "Lidara.UI.Core" }
    $project="$tree/src/$id/$id.csproj"
    $json="$scratch/evaluated.json"
    $expanded="$scratch/expanded.xml"
    dotnet msbuild $project -nologo -v:q -p:Configuration=Release -t:ResolveReferences `
        "-getResultOutputFile:$json" -getItem:ProjectReference,PackageReference,FrameworkReference,ReferencePath,Analyzer,Compile,EmbeddedResource `
        -getProperty:ProjectAssetsFile,MSBuildToolsPath,NetCoreTargetingPackRoot,TargetFramework,NETCoreSdkVersion,UseWPF,UseWindowsForms | Out-Host
    dotnet msbuild $project -p:Configuration=Release "-pp:$expanded" | Out-Host
    $state=Get-Content $json -Raw | ConvertFrom-Json
    $p=$state.Properties
    $items=$state.Items
    $assets=Get-Content $p.ProjectAssetsFile -Raw | ConvertFrom-Json -AsHashtable
    $tfm=if ($Windows) { 'net11.0-windows' } else { 'net11.0' }
    $frameworks=@('Microsoft.NETCore.App')
    if ($Windows) { $frameworks+='Microsoft.WindowsDesktop.App.WPF' }
    if ($p.TargetFramework -ne $tfm -or $p.UseWPF -eq 'true' -or $p.UseWindowsForms -eq 'true' -or
        $items.EmbeddedResource.Count -or (Compare-Object $frameworks @($items.FrameworkReference.Identity))) {
        throw "Unexpected framework or resource in $id"
    }
    if ($Skia -or $Windows -or $Controls) {
        $allowed=@('Lidara.UI.Core/0.5.0-local')
        $refs=@()
        if ($Skia) {
            $allowed+='SkiaSharp/3.119.4','SkiaSharp.NativeAssets.Win32/3.119.4','SkiaSharp.NativeAssets.macOS/3.119.4',
                'HarfBuzzSharp/8.3.1.3','HarfBuzzSharp.NativeAssets.Win32/8.3.1.3','HarfBuzzSharp.NativeAssets.macOS/8.3.1.3'
            $refs='SkiaSharp','HarfBuzzSharp'
        }
        if ((Compare-Object $refs @($items.PackageReference | ForEach-Object Identity)) -or
            ($items.ProjectReference.FullPath -join ',') -ne (Join-Path $tree 'src/Lidara.UI.Core/Lidara.UI.Core.csproj') -or
            (Compare-Object $allowed @($assets.libraries.Keys)) -or
            (Compare-Object $allowed @($assets.targets[$tfm].Keys))) { throw "Unexpected dependencies in $id" }
    } elseif ($items.ProjectReference.Count -or $items.PackageReference.Count -or
        $assets.libraries.Count -or $assets.targets['net11.0'].Count) { throw 'Unexpected Core dependencies' }

    $sdk=$p.MSBuildToolsPath
    $manifests=Join-Path (Split-Path $p.NetCoreTargetingPackRoot) sdk-manifests
    $pack=Join-Path $p.NetCoreTargetingPackRoot Microsoft.NETCore.App.Ref
    foreach ($item in $items.ReferencePath) {
        if ($Windows -and (Test-Within (Join-Path $p.NetCoreTargetingPackRoot Microsoft.WindowsDesktop.App.Ref) $item.FullPath)) { continue }
        if ($Skia -and $item.Filename -eq 'HarfBuzzSharp' -and
            (Test-Within "$($assets.project.restore.packagesPath)/harfbuzzsharp/8.3.1.3" $item.FullPath)) { continue }
        if (($Skia -or $Windows -or $Controls) -and $item.Filename -eq 'Lidara.UI.Core' -and (Test-Within "$tree/src/Lidara.UI.Core" $item.FullPath)) { continue }
        if ($Skia -and $item.Filename -eq 'SkiaSharp' -and
            (Test-Within "$($assets.project.restore.packagesPath)/skiasharp/3.119.4" $item.FullPath)) { continue }
        if (!(Test-Within $pack $item.FullPath)) { throw "Unexpected reference $($item.Identity)" }
    }
    foreach ($item in $items.Analyzer) {
        if (!(Test-Within $sdk $item.FullPath) -and !(Test-Within $pack $item.FullPath)) {
            throw "Unexpected analyzer $($item.Identity)"
        }
    }
    foreach ($item in $items.Compile) {
        if (!(Test-Within "$tree/src/$id" $item.FullPath)) { throw "External source $($item.Identity)" }
    }

    # The preprocessed project includes actual import boundaries even when
    # MSBuildAllProjects only contains the most recent generated targets.
    # Close the file before checking any path. An exception in a partial
    # enumeration would keep a Windows file handle until the next GC.
    $imports=foreach ($line in [IO.File]::ReadAllLines($expanded)) {
        $path=$line.Trim()
        if (![IO.Path]::IsPathFullyQualified($path) -or !(Test-Path -LiteralPath $path -PathType Leaf)) { continue }
        if (Test-Within $sdk $path) { $base=$sdk; $prefix='sdk' }
        elseif (Test-Within $manifests $path) { $base=$manifests; $prefix='sdk-manifests' }
        elseif (Test-Within $tree $path) { $base=$tree; $prefix='tree' }
        else { throw "UI7105 external import $path" }
        "$prefix/"+[IO.Path]::GetRelativePath($base,$path).Replace('\','/')
    }
    $imports=@($imports | Sort-Object -Unique)
    foreach ($expected in 'tree/Directory.Build.props','tree/Directory.Packages.props') {
        if ($expected -notin $imports) { throw "Missing $expected" }
    }
    [ordered]@{
        sdk=$p.NETCoreSdkVersion; tfm=$p.TargetFramework; imports=$imports
        references=@($items.ReferencePath | ForEach-Object { [IO.Path]::GetFileName($_.FullPath) } | Sort-Object)
        analyzers=@($items.Analyzer | ForEach-Object { [IO.Path]::GetFileName($_.FullPath) } | Sort-Object)
    }
}

function Test-Within([string]$directory,[string]$file) {
    $relative=[IO.Path]::GetRelativePath($directory,$file)
    return ![IO.Path]::IsPathRooted($relative) -and $relative -notmatch '^\.\.([\\/]|$)'
}

function Assert-UiPackage([string]$file,[string]$tree,[switch]$Skia,[switch]$Windows,[switch]$Controls) {
    $tfm=if ($Windows) { 'net11.0-windows7.0' } else { 'net11.0' }
    $id=if ($Windows) { 'Lidara.UI.Platform.Windows' } elseif ($Skia) { 'Lidara.UI.Skia' } elseif ($Controls) { 'Lidara.UI.Controls' } else { 'Lidara.UI.Core' }
    $zip=[IO.Compression.ZipFile]::OpenRead($file)
    try {
        $files=$zip.Entries.FullName
        if ('LICENSE' -cnotin $files) { throw 'UI7106 missing license' }
        $allowed='_rels/.rels',"$id.nuspec",'LICENSE','README.md',"lib/$tfm/$id.dll",
                 "lib/$tfm/$id.xml",'[Content_Types].xml','package/services/metadata/core-properties/nuget.psmdcp'
        if ($files.Count -ne $allowed.Count -or (Compare-Object $allowed $files -CaseSensitive)) {
            throw 'UI7107 unexpected package payload'
        }
        foreach ($name in 'LICENSE','README.md',"$id.nuspec") {
            $reader=[IO.StreamReader]::new($zip.GetEntry($name).Open())
            try { $value=$reader.ReadToEnd() } finally { $reader.Dispose() }
            if ($name -eq "$id.nuspec") { $metadata=([xml]$value).package.metadata }
            elseif ($value -cne [IO.File]::ReadAllText("$tree/$name")) { throw "Changed $name" }
        }
        if ($metadata.id -cne $id -or $metadata.version -cne '0.5.0-local' -or
            $metadata.authors -cne 'Творческая группа Lidara InDev' -or $metadata.license.type -ne 'expression' -or
            $metadata.license.InnerText -cne 'MIT' -or $metadata.dependencies.group.targetFramework -ne $tfm -or
            $metadata.dependencies.group.Count -gt 1) { throw 'Invalid package metadata' }
        $deps=@($metadata.SelectNodes(".//*[local-name()='dependency']") | ForEach-Object { "$($_.id)/$($_.version)" })
        if ($Windows) {
            if (($deps -join ',') -ne 'Lidara.UI.Core/0.5.0-local' -or
                ($metadata.frameworkReferences.group.frameworkReference.name -join ',') -ne 'Microsoft.WindowsDesktop.App.WPF') {
                throw 'Invalid Windows package graph'
            }
        } elseif ($Skia) {
            if (Compare-Object @('Lidara.UI.Core/0.5.0-local','SkiaSharp/3.119.4','HarfBuzzSharp/8.3.1.3') $deps) { throw 'Invalid Skia package graph' }
        } elseif ($Controls) {
            if (($deps -join ',') -ne 'Lidara.UI.Core/0.5.0-local' -or $metadata.frameworkReferences) {
                throw 'Invalid Controls package graph'
            }
        } elseif ($deps.Count) { throw 'Invalid Core package graph' }
    } finally { $zip.Dispose() }
}

function Assert-Consumer([string]$consumer,[string]$package) {
    $assets=Get-Content "$consumer/obj/project.assets.json" -Raw | ConvertFrom-Json -AsHashtable
    $key='Lidara.UI.Core/0.5.0-local'
    $lib=$assets.libraries[$key]
    if ($lib.type -ne 'package' -or $assets.libraries.Count -ne 1 -or $assets.targets['net11.0'].Count -ne 1 -or
        $assets.project.restore.frameworks['net11.0'].projectReferences.Count -or
        ($assets.targets['net11.0'][$key].runtime.Keys -join ',') -ne 'lib/net11.0/Lidara.UI.Core.dll') {
        throw 'UI7108 unexpected dependency in consumer'
    }
    $sources=@($assets.project.restore.sources.Keys)
    if ($sources.Count -ne 1 -or [IO.Path]::GetRelativePath($consumer,$sources[0]) -ne 'feed') {
        throw 'Unexpected consumer feed'
    }
    $cache=$assets.project.restore.packagesPath
    $restored=Join-Path $cache $lib.path 'lidara.ui.core.0.5.0-local.nupkg'
    if (!(Test-Within "$consumer/obj" $cache) -or
        (Get-FileHash $restored).Hash -ne (Get-FileHash $package).Hash) { throw 'Wrong restored package' }
}

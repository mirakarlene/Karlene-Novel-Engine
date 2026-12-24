# SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
# SPDX-License-Identifier: MIT

# The sole production project currently needs only the base runtime.
# Audit the evaluated graph, including implicit SDK items and generated imports.
function Get-CoreGraph([string]$tree, [string]$scratch) {
    $project="$tree/src/Lidara.UI.Core/Lidara.UI.Core.csproj"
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
    if ($p.TargetFramework -ne 'net11.0' -or $p.UseWPF -eq 'true' -or $p.UseWindowsForms -eq 'true' -or
        $items.ProjectReference.Count -or $items.PackageReference.Count -or $items.EmbeddedResource.Count -or
        ($items.FrameworkReference.Identity -join ',') -ne 'Microsoft.NETCore.App' -or
        $assets.libraries.Count -or $assets.targets['net11.0'].Count) { throw 'Unexpected Core dependencies' }

    $sdk=$p.MSBuildToolsPath
    $manifests=Join-Path (Split-Path $p.NetCoreTargetingPackRoot) sdk-manifests
    $pack=Join-Path $p.NetCoreTargetingPackRoot Microsoft.NETCore.App.Ref
    foreach ($item in $items.ReferencePath) {
        if (!(Test-Within $pack $item.FullPath)) { throw "Unexpected reference $($item.Identity)" }
    }
    foreach ($item in $items.Analyzer) {
        if (!(Test-Within $sdk $item.FullPath) -and !(Test-Within $pack $item.FullPath)) {
            throw "Unexpected analyzer $($item.Identity)"
        }
    }
    foreach ($item in $items.Compile) {
        if (!(Test-Within "$tree/src/Lidara.UI.Core" $item.FullPath)) { throw "External source $($item.Identity)" }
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

function Assert-CorePackage([string]$file,[string]$tree) {
    $zip=[IO.Compression.ZipFile]::OpenRead($file)
    try {
        $files=$zip.Entries.FullName
        if ('LICENSE' -cnotin $files) { throw 'UI7106 missing license' }
        $allowed='_rels/.rels','Lidara.UI.Core.nuspec','LICENSE','README.md','lib/net11.0/Lidara.UI.Core.dll',
                 'lib/net11.0/Lidara.UI.Core.xml','[Content_Types].xml','package/services/metadata/core-properties/nuget.psmdcp'
        if ($files.Count -ne $allowed.Count -or (Compare-Object $allowed $files -CaseSensitive)) {
            throw 'UI7107 unexpected package payload'
        }
        foreach ($name in 'LICENSE','README.md','Lidara.UI.Core.nuspec') {
            $reader=[IO.StreamReader]::new($zip.GetEntry($name).Open())
            try { $value=$reader.ReadToEnd() } finally { $reader.Dispose() }
            if ($name -eq 'Lidara.UI.Core.nuspec') { $metadata=([xml]$value).package.metadata }
            elseif ($value -cne [IO.File]::ReadAllText("$tree/$name")) { throw "Changed $name" }
        }
        if ($metadata.id -cne 'Lidara.UI.Core' -or $metadata.version -cne '0.1.0-local' -or
            $metadata.authors -cne 'Творческая группа Lidara InDev' -or $metadata.license.type -ne 'expression' -or
            $metadata.license.InnerText -cne 'MIT' -or $metadata.dependencies.group.targetFramework -ne 'net11.0' -or
            $metadata.SelectNodes(".//*[local-name()='dependency']").Count) { throw 'Invalid package metadata' }
    } finally { $zip.Dispose() }
}

function Assert-Consumer([string]$consumer,[string]$package) {
    $assets=Get-Content "$consumer/obj/project.assets.json" -Raw | ConvertFrom-Json -AsHashtable
    $key='Lidara.UI.Core/0.1.0-local'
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
    $restored=Join-Path $cache $lib.path 'lidara.ui.core.0.1.0-local.nupkg'
    if (!(Test-Within "$consumer/obj" $cache) -or
        (Get-FileHash $restored).Hash -ne (Get-FileHash $package).Hash) { throw 'Wrong restored package' }
}

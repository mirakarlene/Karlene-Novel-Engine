# SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
# SPDX-License-Identifier: MIT

# All mutations are confined to disposable copies. A failing command
# counts only when the expected diagnostic is present in its own output.
function Assert-Rejection([string]$code, [scriptblock]$action) {
    try { & $action }
    catch {
        if ($_.Exception.Message -notmatch [regex]::Escape($code)) { throw }
        Write-Host "Rejected as expected: $code"
        return
    }
    throw "Accepted an invalid fixture ($code)"
}

function Invoke-NegativeDotnet([string[]]$arguments) {
    $PSNativeCommandUseErrorActionPreference=$false
    $log=dotnet @arguments 2>&1
    if ($LASTEXITCODE) { throw ($log -join [Environment]::NewLine) }
}

function Test-NegativeFixtures([string]$tree,[string]$sandbox,[string]$package) {
    # Pack an unrelated local library and a helper that brings it in
    # transitively. Neither source nor packages come from another product.
    $foreign="$sandbox/foreign"
    $feed="$sandbox/probe-feed"
    [void](New-Item -ItemType Directory $foreign,$feed)
    $foreignProject="$foreign/KNE.Marker.csproj"
    $standalone='<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>'
    Set-Content $foreignProject $standalone
    Set-Content "$foreign/Marker.cs" 'public sealed class Marker { }'
    dotnet pack $foreignProject -c Release -o $feed -p:RestoreSources=$feed -v:q
    $helper=New-Item -ItemType Directory "$sandbox/helper"
    $helperProject="$helper/Helper.csproj"
    Set-Content $helperProject ($standalone.Replace('</Project>','<ItemGroup><PackageReference Include="KNE.Marker" Version="1.0.0" /></ItemGroup></Project>'))
    dotnet pack $helperProject -c Release -o $feed -p:RestoreSources=$feed -v:q

    $project="$tree/src/Lidara.UI.Core/Lidara.UI.Core.csproj"
    $original=Get-Content $project -Raw
    function Add-ProbeItem([string]$item) {
        Set-Content $project ($original.Replace('</Project>',"<ItemGroup>$item</ItemGroup></Project>"))
    }
    Add-ProbeItem '<ProjectReference Include="../../../foreign/KNE.Marker.csproj" />'
    Assert-Rejection 'UI7101' { Invoke-NegativeDotnet @('msbuild',$project,'-t:CheckCoreBoundary') }
    Add-ProbeItem '<PackageReference Include="Helper" />'
    Assert-Rejection 'UI7102' { Invoke-NegativeDotnet @('msbuild',$project,'-t:CheckCoreBoundary') }
    Add-ProbeItem '<Reference Include="KNE.Marker"><HintPath>../../../foreign/bin/Release/net11.0/KNE.Marker.dll</HintPath></Reference>'
    Assert-Rejection 'UI7103' { Invoke-NegativeDotnet @('build',$project,'-c','Release','--no-restore') }
    Set-Content "$sandbox/parent.props" '<Project><PropertyGroup><FromParent>true</FromParent></PropertyGroup></Project>'
    Set-Content $project ($original.Replace('</Project>','<Import Project="../../../parent.props" /></Project>'))
    Assert-Rejection 'UI7105' { Get-CoreGraph $tree $sandbox }
    Set-Content $project $original

    # No real graphics package is required to exercise the API scanner.
    Set-Content "$tree/src/Lidara.UI.Core/Leak.cs" 'namespace SkiaSharp { public sealed class SKCanvas {} } namespace Lidara.UI.Core { public sealed class Leak { public SkiaSharp.SKCanvas Canvas => new(); } }'
    Assert-Rejection 'UI7104' {
        Invoke-NegativeDotnet @('test',"$tree/tests/Lidara.UI.Core.Tests",'-c','Release','--no-restore','--filter','FullyQualifiedName~PublicSurfaceIsPortable')
    }

    $consumer=New-Item -ItemType Directory "$sandbox/indirect"
    $sample=Get-Content "$tree/samples/Minimal/Minimal.csproj" -Raw
    Set-Content "$consumer/Minimal.csproj" ($sample.Replace('</ItemGroup>','<PackageReference Include="Helper" Version="1.0.0" /></ItemGroup>'))
    Copy-Item $package $feed
    dotnet restore "$consumer/Minimal.csproj" --source $feed -v:q
    $resolved=Get-Content "$consumer/obj/project.assets.json" -Raw | ConvertFrom-Json -AsHashtable
    if (!$resolved.targets['net11.0']['Helper/1.0.0'].dependencies['KNE.Marker']) { throw 'Fixture did not resolve' }
    Assert-Rejection 'UI7108' { Assert-Consumer $consumer $package }

    foreach ($code in 'UI7106','UI7107') {
        $copy="$sandbox/$code.nupkg"
        Copy-Item $package $copy
        $zip=[IO.Compression.ZipFile]::Open($copy,[IO.Compression.ZipArchiveMode]::Update)
        try {
            if ($code -eq 'UI7106') { $zip.GetEntry('LICENSE').Delete() }
            else { [void]$zip.CreateEntry('content/KNE/theme.png') }
        } finally { $zip.Dispose() }
        Assert-Rejection $code { Assert-CorePackage $copy $tree }
    }
}

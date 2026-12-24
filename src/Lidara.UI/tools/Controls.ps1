# SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
# SPDX-License-Identifier: MIT

function Publish-ControlsSample($tree,$work,$feed,$skiaApp,$expected) {
    $client="$work/controls-client"
    $app="$work/controls-app"
    $project="$client/Controls.csproj"
    Copy-Inputs "$tree/samples/Controls" $client

    # This application must run unchanged from packages. Remove every path
    # to the checkout before the first restore, including the negative one.
    [xml]$xml=Get-Content $project -Raw
    foreach ($ref in @($xml.SelectNodes('//ProjectReference'))) {
        $pkg=$xml.CreateElement('PackageReference')
        $pkg.SetAttribute('Include',[IO.Path]::GetFileNameWithoutExtension($ref.Include))
        $pkg.SetAttribute('Version','[0.5.0-local]')
        [void]$ref.ParentNode.ReplaceChild($pkg,$ref)
    }
    $xml.Save($project)
    $env:NUGET_PACKAGES="$client/cache"
    Assert-Rejection 'NU1101' {
        Invoke-NegativeDotnet @('restore',$project,'--source',$feed,'--configfile',"$work/NuGet.Config")
    }
    $env:NUGET_PACKAGES="$work/cache"
    dotnet pack "$tree/src/Lidara.UI.Controls" -c Release --no-build -o $feed | Out-Host
    $package="$feed/Lidara.UI.Controls.0.5.0-local.nupkg"
    Assert-UiPackage $package $tree -Controls
    $env:NUGET_PACKAGES="$client/cache"
    $timer=[Diagnostics.Stopwatch]::StartNew()
    dotnet restore $project --source $feed --configfile "$work/NuGet.Config" | Out-Host
    $timer.Stop()
    $assets=Get-Content "$client/obj/project.assets.json" -Raw | ConvertFrom-Json -AsHashtable
    $expected+='Lidara.UI.Controls/0.5.0-local'
    if ((Compare-Object $expected @($assets.libraries.Keys)) -or
        $assets.project.restore.sources.Count -ne 1 -or
        [IO.Path]::GetFullPath(@($assets.project.restore.sources.Keys)[0]) -ne [IO.Path]::GetFullPath($feed)) {
        throw 'Unexpected Controls dependencies or source'
    }
    foreach ($lib in $assets.libraries.Values) {
        $file=$lib.path.Replace('/','.')+'.nupkg'
        if ($lib.type -ne 'package' -or
            (Get-FileHash "$client/cache/$($lib.path)/$file").Hash -ne (Get-FileHash "$feed/$file").Hash) {
            throw "Incorrect Controls restore for $file"
        }
    }

    dotnet publish $project -c Release --no-restore -o $app | Out-Host
    Copy-Item "$skiaApp/LICENSE","$skiaApp/*.txt" $app
    foreach ($module in 'Core','Controls','Skia','Platform.Windows') {
        $id="Lidara.UI.$module"
        $tfm=if ($module -eq 'Platform.Windows') { 'net11.0-windows' } else { 'net11.0' }
        if ((Get-FileHash "$app/$id.dll").Hash -ne
            (Get-FileHash "$tree/src/$id/bin/Release/$tfm/$id.dll").Hash) {
            throw "Wrong published $id"
        }
    }
    $files=@(Get-ChildItem $app -File -Recurse | ForEach-Object { [IO.Path]::GetRelativePath($app,$_.FullName) })
    if ($files -match '\.(cs|csproj)$|^KNE\.') { throw 'Unexpected sample payload' }
    [ordered]@{ sha256=(Get-FileHash $package).Hash; dependencies=$expected; published=$files; missing='NU1101'
        restoreMs=$timer.Elapsed.TotalMilliseconds
        bytes=(Get-ChildItem $app -File -Recurse | Measure-Object Length -Sum).Sum }
}

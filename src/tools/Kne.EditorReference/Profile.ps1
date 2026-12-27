# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Base,[Parameter(Mandatory)][string]$Output,
      [Parameter(Mandatory)][string]$TraceTool)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$env:KNE_EDITOR_TRACETOOL=(Resolve-Path -LiteralPath $TraceTool).Path
$basePath=(Resolve-Path -LiteralPath $Base).Path
$src="$basePath/tree/src"
$dir=(New-Item -ItemType Directory -Path $Output).FullName
# Never patch a working checkout. Require a disposable archive matching
# the pinned hashes and refuse links through the intermediate directories.
if(!(Test-Path "$basePath/source.zip") -or !(Test-Path "$src/KNE.Tests/EditorInputs.cs")){throw 'Expected Run.ps1 output'}
foreach($parent in "$basePath/tree",$src,"$src/KNE","$src/KNE/Editor","$src/KNE/Editor/Script","$src/KNE.Tests"){
    if((Get-Item -LiteralPath $parent).Attributes -band [IO.FileAttributes]::ReparsePoint){throw $parent}
}
& "$PSScriptRoot/Inventory.ps1" -Output "$dir/inventory" -Source $src -Verify
$scriptDir="$src/KNE/Editor/Script"
$canvas="$scriptDir/ScriptEditor.Canvas.cs"
$document="$scriptDir/ScriptDocument.cs"
$editor="$scriptDir/ScriptEditor.xaml.cs"
$meter="$scriptDir/GraphMeter.cs"
$fixture="$src/KNE.Tests/EditorProfile.cs"
foreach($file in $meter,$fixture){if(Test-Path $file){throw "Existing $file"}}
$original=@{}
foreach($file in $canvas,$document,$editor){
    if((Get-Item $file).LinkType){throw $file}
    $original[$file]=[IO.File]::ReadAllBytes($file)
}
function Add-Probe([string]$code,[string]$marker,[string]$value){
    if($code.IndexOf($marker) -lt 0 -or $code.IndexOf($marker) -ne $code.LastIndexOf($marker)){throw $marker}
    return $code.Replace($marker,$value)
}
try{
    $code=[IO.File]::ReadAllText($canvas).Replace("`r`n","`n")
    foreach($name in 'RenderCanvasGraph','RenderCanvasLinks','PositionResizeHandles'){
        $key="private void $name()`n    {"
        $code=Add-Probe $code $key ($key+' using var total = new Segment("'+$name+'");')
    }
    $code=Add-Probe $code 'card.SizeChanged += (_, _) => RenderLinks();' 'card.SizeChanged += (_, _) => OnMeasuredSizeChange();'
    $code=Add-Probe $code 'var node = Document!.Graph!.Nodes.Single(n => n.Id == nodeId);' 'Anchors++; var node = Document!.Graph!.Nodes.Single(n => n.Id == nodeId);'
    $key='foreach (var link in links) GraphCanvas.Children.Remove(link);'
    $code=Add-Probe $code $key ('using(new Segment("remove")) { '+$key+' }')
    $key='var map = graph.Nodes.ToDictionary(n => n.Id);'
    $code=Add-Probe $code $key ('using(new Segment("build")) { '+$key)
    $code=Add-Probe $code 'PositionResizeHandles();' 'Connections += links.Count / 2; } PositionResizeHandles();'
    [IO.File]::WriteAllText($canvas,$code)
    $code=Add-Probe ([IO.File]::ReadAllText($document)) 'Graph = VisualScript.Parse(content);' 'using(new ScriptEditor.Segment("parse")) { Graph = VisualScript.Parse(content); }'
    $code=Add-Probe $code 'string content = await File.ReadAllTextAsync(path, cancellationToken);' 'string content; using(new ScriptEditor.Segment("read")) { content = await File.ReadAllTextAsync(path, cancellationToken); }'
    [IO.File]::WriteAllText($document,$code)
    $code=Add-Probe ([IO.File]::ReadAllText($editor)) 'var project = await ProjectLoader.LoadProjectAsync(root);' 'using var projectClock = new Segment("project-and-index"); var project = await ProjectLoader.LoadProjectAsync(root);'
    $code=Add-Probe $code 'frameCatalog = await Task.Run(() => FrameCatalog.Load(project));' 'using(new Segment("index")) { frameCatalog = await Task.Run(() => FrameCatalog.Load(project)); }'
    [IO.File]::WriteAllText($editor,$code)
    Copy-Item "$PSScriptRoot/GraphMeter.cs.txt" $meter
    Copy-Item "$PSScriptRoot/Profile.cs.txt" $fixture
    & "$PSScriptRoot/Measure.ps1" -Base $basePath -Output "$dir/profile" -Mode Profile
}finally{
    foreach($file in $canvas,$document,$editor){[IO.File]::WriteAllBytes($file,$original[$file])}
    foreach($file in $meter,$fixture){if(Test-Path -LiteralPath $file){Remove-Item -LiteralPath $file}}
}
& "$PSScriptRoot/Inventory.ps1" -Output "$dir/restored" -Source $src -Verify

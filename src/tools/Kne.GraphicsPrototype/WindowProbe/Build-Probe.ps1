# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

param([Parameter(Mandatory)][string]$Root, [Parameter(Mandatory)][string]$SdkBin, [switch]$BaseOnly)
$ErrorActionPreference = 'Stop'
$layer = Get-Content "$SdkBin/VkLayer_khronos_validation.json" -Raw | ConvertFrom-Json
"SDK layer $($layer.layer.api_version), .NET $(dotnet --version)" | Set-Content "$root/version.txt"
$probe = "$PSScriptRoot/bin/Release/net11.0/Kne.GraphicsPrototype.WindowProbe.dll"
dotnet build "$PSScriptRoot/Kne.GraphicsPrototype.WindowProbe.csproj" -c Release
if ($LASTEXITCODE) { throw 'Build failed' }
if ($BaseOnly) { Copy-Item "$PSScriptRoot/../../../KNE.Graphics.Output/Shaders/Scene.frag" "$root/Scene.frag" }
else {
    dotnet $probe emit-effects "$root/Scene.frag"
    if ($LASTEXITCODE) { throw 'Graph compiler' }
}
foreach ($s in 'vert','frag') {
    & "$SdkBin/spirv-val.exe" --target-env vulkan1.0 "$PSScriptRoot/../../../KNE.Graphics.Output/Shaders/Scene.$s.spv"
    if ($LASTEXITCODE) { throw "Embedded SPIR-V $s" }
    $source = if ($s -eq 'vert') { "$PSScriptRoot/../../../KNE.Graphics.Output/Shaders/Scene.vert" } else { "$root/Scene.frag" }
    & "$SdkBin/glslangValidator.exe" -V $source -o "$root/$s.spv"
    if ($LASTEXITCODE) { throw "GLSL $s" }
    & "$SdkBin/spirv-val.exe" --target-env vulkan1.0 "$root/$s.spv"
    if ($LASTEXITCODE) { throw "SPIR-V $s" }
}

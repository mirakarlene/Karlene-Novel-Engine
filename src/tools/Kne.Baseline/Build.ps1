$ErrorActionPreference = 'Stop'
dotnet build (Join-Path $PSScriptRoot 'Kne.Baseline.csproj') -c Release
if ($LASTEXITCODE) { throw 'Baseline build failed' }
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
$vs = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$vs) { throw 'Windows SDK and MSVC x64 required' }
Import-Module (Join-Path $vs 'Common7/Tools/Microsoft.VisualStudio.DevShell.dll')
Enter-VsDevShell -VsInstallPath $vs -SkipAutomaticLocation -DevCmdArguments '-arch=amd64 -host_arch=amd64'
$bin = Join-Path $PSScriptRoot 'bin/Release/net11.0-windows'
& cl.exe /nologo /std:c++20 /EHsc /O2 /W4 "$PSScriptRoot/Observe.cpp" "/Fo$bin/Observe.obj" "/Fe$bin/Observe.exe" /link windowsapp.lib user32.lib d3d11.lib
if ($LASTEXITCODE) { throw 'Capture observer build failed' }

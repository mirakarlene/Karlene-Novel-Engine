# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
$ErrorActionPreference = 'Stop'
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
$vs = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$vs) { throw 'Windows SDK and MSVC x64 required' }
Import-Module (Join-Path $vs 'Common7/Tools/Microsoft.VisualStudio.DevShell.dll')
Enter-VsDevShell -VsInstallPath $vs -SkipAutomaticLocation -DevCmdArguments '-arch=amd64 -host_arch=amd64'
$bin = Join-Path $PSScriptRoot 'bin/Release/net11.0'
New-Item $bin -ItemType Directory -Force | Out-Null
& cl.exe /nologo /std:c++20 /EHsc /O2 /W4 /LD "$PSScriptRoot/Linear.cpp" "/Fo$bin/Linear.obj" "/Fe$bin/KneLinear.dll" /link windowsapp.lib user32.lib d3d11.lib dwmapi.lib
if ($LASTEXITCODE) { throw 'Linear capture build failed' }

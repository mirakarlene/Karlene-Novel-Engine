# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.0
param([Parameter(Mandatory)][string]$Root)
$ErrorActionPreference='Stop'
if (Test-Path -LiteralPath $Root) { throw 'Use a new report directory' }
$dir=(New-Item -ItemType Directory -Path $Root).FullName
$settings=@{
    KNE_CANVAS_TEST='1'
    KNE_GPU_TEST='1'
    KNE_TEST_PROFILE='GPU'
    KNE_EMBEDDING_REPORT=$dir
}
$old=@{}
try {
    foreach ($key in $settings.Keys) {
        $old[$key]=[Environment]::GetEnvironmentVariable($key)
        [Environment]::SetEnvironmentVariable($key,$settings[$key])
    }
    dotnet test "$PSScriptRoot/../../KNE.Tests" -c Release --no-build --results-directory $dir --logger 'trx;LogFileName=creation.trx' --filter 'FullyQualifiedName~PreviewEmbeddingTests.CreationRoute'
    if ($LASTEXITCODE) { throw 'Creation route failed' }
    # A missing experimental build can leave dotnet test with no matching
    # tests and a zero exit code. Check every API, size and capture by name.
    foreach ($api in 'Vulkan','OpenGL') {
        foreach ($width in 1100,1500) {
            $stages=@('name','mode','preview','licenses','holder','invalid','setup','collision',
                'compatibility','newer','issues','analysis')
            if ($width -eq 1500) { $stages+='storage' }
            foreach ($stage in $stages) {
                $file=Join-Path $dir "creation-$api-$width-$stage.png"
                if (!(Test-Path -LiteralPath $file -PathType Leaf)) { throw "Missing $file" }
            }
        }
    }
}
finally {
    foreach ($key in $old.Keys) { [Environment]::SetEnvironmentVariable($key,$old[$key]) }
}

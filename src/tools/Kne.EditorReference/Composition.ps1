# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later
#requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$Root,
    [Parameter(Mandatory)][ValidateSet(640,1280)][int]$Width,
    [string]$PresentMon,
    [switch]$Plain,
    [string]$TraceLibrary = "$env:USERPROFILE/.nuget/packages/microsoft.diagnostics.tracing.traceevent/3.1.21/lib/netstandard2.0"
)

$ErrorActionPreference = 'Stop'
if (Test-Path -LiteralPath $Root) { throw 'Use an empty new directory for each capture' }
$dir = (New-Item -ItemType Directory -Path $Root).FullName
$session = "KNE-Composition-$PID"
$provider = '{E13B77A8-14B6-11DE-8069-001B212B5009}'
$etl = Join-Path $dir wpf.etl
$running = $false
if (!$Plain) {
    $PresentMon = (Resolve-Path -LiteralPath $PresentMon).Path
    if ((Get-FileHash -LiteralPath $PresentMon).Hash -ne '809C339627136CB618B1C702A330045614D90BED42A9A4C74F0D817D8142845A') {
        throw 'Expected PresentMon 2.6.1 x64'
    }
    Add-Type -Path "$TraceLibrary/Microsoft.Diagnostics.FastSerialization.dll"
    Add-Type -Path "$TraceLibrary/Microsoft.Diagnostics.Tracing.TraceEvent.dll"
}
$settings = @{
    KNE_GPU_TEST='1'; KNE_TEST_PROFILE='GPU'; KNE_EMBEDDING_DESKTOP='1'
    KNE_EMBEDDING_REPORT=$dir; KNE_EDITOR_PM=$PresentMon
    KNE_COMPOSITION=$(if ($Plain) { 'plain' } else { 'trace' })
}
$old = @{}
try {
    foreach ($key in $settings.Keys) {
        $old[$key] = [Environment]::GetEnvironmentVariable($key)
        [Environment]::SetEnvironmentVariable($key,$settings[$key])
    }
    if (!$Plain) {
        # Graphics events only. No provider registration or system changes.
        logman start $session -ets -o $etl -p $provider 0x1000 5 -ct perf
        if ($LASTEXITCODE) { throw 'Cannot start WPF ETW' }
        $running = $true
    }
    dotnet test "$PSScriptRoot/../../KNE.Tests" -c Release --no-build --results-directory $dir --logger 'trx;LogFileName=motion.trx' --filter "FullyQualifiedName~PreviewEmbeddingTests.CompositionMotion&DisplayName~$Width"
    if ($LASTEXITCODE -or !(Test-Path "$dir/OpenGL.csv")) { throw 'Incomplete motion run' }
}
finally {
    foreach ($key in $old.Keys) { [Environment]::SetEnvironmentVariable($key,$old[$key]) }
    if ($running) {
        logman stop $session -ets
        if ($LASTEXITCODE) { throw "Cannot stop $session" }
    }
}
if ($Plain) { return }

# Keep only the test process and the scheduling, queue, render and present
# events from the local WPF manifest. No ETL or system handles in the report.
$testProcess = [int](Import-Csv "$dir/run.csv").pid
$src = [Microsoft.Diagnostics.Tracing.ETWTraceEventSource]::new($etl)
try {
    $rows = [Collections.Generic.List[string]]::new()
    $rows.Add('qpc,tid,id')
    $guid = [guid]$provider
    $src.add_AllEvents({
        param($e)
        if ($e.ProcessID -ne $testProcess -or $e.ProviderGuid -ne $guid) { return }
        $id = [int]$e.ID
        if ($id -in (11027..11036) -or $id -in (11045..11064)) {
            $rows.Add("$($e.TimeStampQPC),$($e.ThreadID),$id")
        }
    })
    # Explicit invocation avoids a PowerShell DynamicObject return type
    # mismatch in TraceEvent 3.1.21. Timestamps remain in raw QPC ticks.
    if (!$src.GetType().GetMethod('Process', [type[]]@()).Invoke($src,@()) -or $src.EventsLost -or $rows.Count -lt 2) {
        throw "Incomplete ETW stream, lost $($src.EventsLost)"
    }
    [IO.File]::WriteAllLines("$dir/wpf-events.csv", $rows)
}
finally { $src.Dispose() }

# SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
# SPDX-License-Identifier: GPL-3.0-or-later

# Isolate the recurring OpenGL recording stall without adding timestamps
# to the shipped backend or to the paired measurements. Run in fresh pwsh.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output,[string]$Revision='54b8baa',
      [switch]$LongPair)
$ErrorActionPreference='Stop'
[Threading.Thread]::CurrentThread.CurrentCulture=[Globalization.CultureInfo]::InvariantCulture
$root=(New-Item -ItemType Directory -Path $Output).FullName
$repo=(Resolve-Path "$PSScriptRoot/../../../..").Path
$sha=git -C $repo rev-parse --verify --end-of-options "$Revision^{commit}"
if ($LASTEXITCODE) { throw 'Revision' }
git -C $repo archive --format=zip "--output=$root/source.zip" $sha src LICENSE LICENSE-EXCEPTION docs/architecture/phase-5/references docs/architecture/phase-6/references
if ($LASTEXITCODE) { throw 'Archive' }
[IO.Compression.ZipFile]::ExtractToDirectory("$root/source.zip","$root/tree")
$src="$root/tree/src"
$probe="$src/tools/Kne.GraphicsPrototype/WindowProbe"
function Insert-Probe($path,$anchor,$code) {
    $text=[IO.File]::ReadAllText($path)
    if ($text.Split([string[]]@($anchor),[StringSplitOptions]::None).Length -ne 2) { throw "Ambiguous anchor $anchor" }
    [IO.File]::WriteAllText($path,$text.Replace($anchor,"$code`n        $anchor"))
}
# One GL render thread. Write only after the timed interval, so console
# and file buffering cannot explain a stall at a repeatable frame number.
@'
using System.Diagnostics;
namespace KNE.Graphics.Backends;
internal static class GlSample
{
    static readonly List<(long Frame,string Part,long Ticks)> Spans = new(65536);
    static long begin,frame;
    public static void Start(long id) { frame=id; begin=Stopwatch.GetTimestamp(); }
    public static void Mark(string part)
    {
        long end=Stopwatch.GetTimestamp();
        Spans.Add((frame,part,end-begin));
        begin=end;
    }
    public static void Save(string folder)
    {
        File.WriteAllLines(Path.Combine(folder,"spans.csv"),
            Spans.Select(v=>FormattableString.Invariant($"{v.Frame},{v.Part},{1000d*v.Ticks/Stopwatch.Frequency:F5}"))
                .Prepend("frame,part,ms"));
    }
}
'@ | Set-Content "$src/KNE.Graphics.Backends/GlSample.cs"
$gl="$src/KNE.Graphics.OpenGL/GlFrames.cs"
$skia="$src/KNE.Graphics.Backends/SkiaLayer.cs"
$budget="$probe/BudgetProbe.cs"
Insert-Probe $gl 'long waited = Stopwatch.GetTimestamp();' 'KNE.Graphics.Backends.GlSample.Start(frame.Id.Frame);'
Insert-Probe $gl 'if (split < end || frame.Transition != null)' 'KNE.Graphics.Backends.GlSample.Mark("quads");'
Insert-Probe $skia 'surface.Flush(false, false);' 'GlSample.Mark("draw");'
Insert-Probe $skia 'context.Submit(false);' 'GlSample.Mark("flush");'
Insert-Probe $gl 'gl.BindFramebuffer(FramebufferTarget.DrawFramebuffer,overlay ? filteredBuffer : 0);' 'KNE.Graphics.Backends.GlSample.Mark("submitAndRestore");'
Insert-Probe $gl 'if (Capture is { } capture)' 'KNE.Graphics.Backends.GlSample.Mark("blit");'
Insert-Probe $gl 'long submitted = Stopwatch.GetTimestamp();' 'KNE.Graphics.Backends.GlSample.Mark("fence");'
Insert-Probe $budget 'var view = window.View;' 'KNE.Graphics.Backends.GlSample.Save(folder);'
# Match the live path's pre-command wait while keeping worker and WGC absent.
$code=[IO.File]::ReadAllText($budget)
$anchor='if (version==6 && observe!=null)'
if (!$code.Contains($anchor)) { throw 'No idle gate' }
[IO.File]::WriteAllText($budget,$code.Replace($anchor,'if (version==6 && Environment.GetEnvironmentVariable("KNE_IDLE")=="1")'))
Push-Location $src
try {
    dotnet build "$probe/Kne.GraphicsPrototype.WindowProbe.csproj" -c Release *> "$root/build.log"
    if ($LASTEXITCODE) { Get-Content "$root/build.log" -Tail 10; throw 'Probe build' }
    # Keep the original short series for 6.9. The long pair also catches
    # work deferred beyond the ten-second window, without adding idle time.
    $env:KNE_BUDGET_SECONDS=if ($LongPair) { '90' } else { '10' }
    $env:KNE_BUDGET_OBSERVER=$null
    $cases=if ($LongPair) { '1-noTier','1-normal' }
           else { '1-normal','1-idle','1-noTier','2-noTier','2-idle','2-normal' }
    $rows=foreach ($id in $cases) {
        $env:KNE_IDLE=if ($id.EndsWith('idle')) {'1'} else {'0'}
        $env:DOTNET_TieredCompilation=if ($id.EndsWith('noTier')) {'0'} else {$null}
        $dir="$root/$id"
        dotnet "$probe/bin/Release/net11.0/Kne.GraphicsPrototype.WindowProbe.dll" replay-budget gl $root $dir "$root/tree/docs/architecture/phase-6/references/1280" *> "$dir.log"
        if ($LASTEXITCODE) { throw "Replay $id" }
        $d=Get-Content "$dir/budget.json" -Raw | ConvertFrom-Json
        $motion=@($d.raw | Where-Object Phase -eq 'motion')
        $slow=$motion | Sort-Object record -Descending | Select-Object -First 1
        $spans=Import-Csv "$dir/spans.csv" | Where-Object { [long]$_.frame -eq $slow.Frame }
        if (!$d.Balanced -or !$spans) { throw "Trace $id" }
        $cost=$spans | Sort-Object { [double]$_.ms } -Descending | Select-Object -First 1
        [pscustomobject]@{run=$id;sent=$motion.Count;frame=$slow.Frame;recordMs=$slow.record;gpuMs=$slow.gpu
            part=$cost.part;partMs=$cost.ms;frame445Ms=($motion | Where-Object Frame -eq 445).record}
        Write-Host "$id passed"
    }
    $rows | Export-Csv "$root/stalls.csv"
} finally { Pop-Location }

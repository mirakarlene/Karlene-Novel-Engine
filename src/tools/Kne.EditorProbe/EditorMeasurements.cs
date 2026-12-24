// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using Lidara.UI.Controls;
using Lidara.UI.Core;
using Lidara.UI.Skia;
using SkiaSharp;
using Xunit;
using static Kne.EditorProbe.Fixtures;

namespace Kne.EditorProbe;

// Run alone for timings. Keep correctness assertions independent of machine
// speed. End the sample at frame delivery, before rasterization and readback.
[CollectionDefinition("Editor measurements",DisableParallelization=true)]
public sealed class MeasurementCollection;

[Collection("Editor measurements")]
public sealed class EditorMeasurements
{
    private sealed class Sink : IFrameReceiver
    {
        public void Receive(UiFrame frame) { }
    }

    [Theory]
    [InlineData(640)]
    [InlineData(1280)]
    public void MeasureLayout(int size)
    {
        using var font = SKTypeface.FromFamilyName("Segoe UI");
        using var metrics = new SkiaReceiver(()=>null,typeface:font);
        using var root = new UiRoot(new Sink(),metrics);
        var viewport = size==640 ? new UiViewport(1628,994,144) : new UiViewport(2228,1369,144);
        root.SetViewport(viewport);
        var rows = new List<string> { "size,case,index,us,bytes,created,reused,updated,measured,arranged,commands" };
        void Measure(string name,Action<int> change)
        {
            // Same ten warmups and 120 changes as Capture.cs.txt. Do not
            // include report formatting, graph indexing or fixture loading.
            for (int i=0;i<130;i++)
            {
                var old = root.Statistics;
                var layout = root.LayoutStatistics;
                long bytes = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                change(i);
                long elapsed = Stopwatch.GetTimestamp()-start;
                bytes = GC.GetAllocatedBytesForCurrentThread()-bytes;
                if (i<10) continue;
                var next = root.Statistics;
                var after = root.LayoutStatistics;
                Assert.True(after.Commands>layout.Commands);
                rows.Add(FormattableString.Invariant($"{size},{name},{i-10},{elapsed*1e6/Stopwatch.Frequency:F3},{bytes},{next.Created-old.Created},{next.Reused-old.Reused},{next.Updated-old.Updated},{after.Measured-layout.Measured},{after.Arranged-layout.Arranged},{after.Commands-layout.Commands}"));
            }
        }

        foreach (bool mvvm in new[]{true,false})
        {
            using var inspector = new Inspector(root,mvvm);
            var document = Create();
            inspector.Open(document);
            var field = inspector.Node("edit-1").Id;
            Measure(mvvm ? "mvvm" : "mvu",i=>root.Input.SetValue(field,i%2==0 ? "К мор" : "К морю"));
            Assert.Equal(130,document.Revision);
            Assert.Equal("К морю",inspector.Node("port-1").Semantics.Name);
        }
        var graph = new GraphViewport(Source(1000));
        root.ReplaceDocument(graph.Describe(viewport.LogicalSize,new(0,0,1)));
        root.TryPresent();
        Measure("pan",i=>
        {
            root.SetContent(graph.Describe(viewport.LogicalSize,new(-5*i,0,1)));
            root.TryPresent();
        });
        var list = new UiControls(UiTheme.Light);
        viewport = size==640 ? new(938,664,144) : new(1898,1024,144);
        root.SetViewport(viewport);
        int page = (int)((viewport.LogicalSize.Height-4)/32);
        Measure("scroll",i=>
        {
            int target = i*73%10000;
            root.SetContent(list.VirtualList("rows","Строки",10000,page,
                j=>new("row-"+j,$"Sample {j:D5}"),new(Math.Max(0,target-page+1),target),_=>{}));
            root.TryPresent();
        });
        Assert.Equal(481,rows.Count);
        if (Environment.GetEnvironmentVariable("KNE_EDITOR_PROBE") is { Length:>0 } path)
        {
            Directory.CreateDirectory(path);
            File.WriteAllLines(Path.Combine(path,$"layout-{size}.csv"),rows);
        }
    }
}

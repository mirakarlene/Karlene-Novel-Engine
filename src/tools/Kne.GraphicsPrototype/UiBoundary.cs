// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#:property PublishAot=false
#:project ../../KNE.Graphics.Abstractions/KNE.Graphics.Abstractions.csproj
#:project ../../KNE.Graphics.Typography/KNE.Graphics.Typography.csproj
using KNE.Graphics.Abstractions;
using KNE.Graphics.Typography;

// KNE side of the adapter. A standalone UI package need not reference
// these assemblies. The host supplies the target, font service and clock.
using var fonts = new TextEngine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts));
foreach (double dpi in new[] { 1, 1.25, 1.5, 2 })
{
    var output = new Receiver();
    var projection = new Projection(0,0,dpi,dpi);
    var id = new FrameId(1,1,1,1);
    var measured = Submit(output,fonts,id,projection,default);
    var frame = output.Current!;
    var label = frame.Commands.Single(c=>c.Paint is Text);
    var hit = measured.Clusters.First(h=>h.Bounds.Width>0 && h.Bounds.Height>0);
    var pixel = projection.Pixels(hit.Bounds);
    double x = label.Bounds.X*dpi + pixel.X + pixel.Width/2;
    double y = label.Bounds.Y*dpi + pixel.Y + pixel.Height/2;
    if (measured.Hit(label,projection,x,y)!=hit || measured.Hit(label,projection,-1,y)!=null)
        throw new InvalidDataException("Incorrect hit or clip");
    try
    {
        Submit(output,fonts,id with { Frame=2 },projection,new CancellationToken(true));
        throw new InvalidOperationException("Accepted a cancelled frame");
    }
    catch (OperationCanceledException) when (output.Current==frame) { }
    Console.WriteLine($"{dpi*96} DPI {frame.Width}x{frame.Height}, {measured.Lines.Length} lines, hit and cancel passed");
}

static TextMetrics Submit(IDrawingTarget output,ITextMetrics fonts,FrameId id,Projection view,CancellationToken stop)
{
    stop.ThrowIfCancellationRequested();
    Rect area = new(0,0,320,120);
    Rect bounds = new(16,12,288,96);
    var text = new Text("Пример A\u0301","Segoe UI","ru",24,400,0xffffffff,[]);
    var metrics = fonts.Measure(bounds,text);
    var plan = FramePlan.Compose([
        new(area,area,new Rectangle(0xff181228)),
        new(bounds,area,text)
    ],ResourceTable.Empty);
    var frame = new DrawingFrame(id,view,TimeSpan.Zero,plan)
    {
        Width=Projection.Physical(area.Width,view.ScaleX),
        Height=Projection.Physical(area.Height,view.ScaleY)
    };
    // Finish the immutable plan before publishing. The owner also checks
    // generation and resource revision when async results reach its queue.
    stop.ThrowIfCancellationRequested();
    output.Present(frame);
    return metrics;
}

sealed class Receiver : IDrawingTarget
{
    internal DrawingFrame? Current { get; private set; }
    public void Present(DrawingFrame frame) => Current = frame;
}

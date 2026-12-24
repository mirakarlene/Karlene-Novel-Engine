// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using KNE.Graphics.Abstractions;
using SkiaSharp;

namespace Kne.GraphicsPrototype.WindowProbe;

internal static unsafe partial class SceneProbe
{
    // Character animations use the same Skia painter as the GPU. Sample the
    // plain range separately to catch accidental effects on {normal} spans.
    private static void CheckEffects(SceneTypography typography)
    {
        var engine = typography.Engine;
        using var bitmap = new SKBitmap(360,96);
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint();
        var label = new Text("Wave          fixed","Segoe UI","en",30,400,0xffffffff,
            [new(0,4,400,false,30,0xffffffff),
             new(14,5,400,false,30,0xffffffff) { Decoration = new(true,false,null,null,null,false,false,false,0,1) }]);
        Rect area = new(12,26,336,64);
        var metrics = engine.Measure(area,label);
        int middle = (int)(area.X+metrics.Clusters.First(h => h.Start == 14).Bounds.X)-5;
        int layouts = engine.Layouts;
        foreach (var kind in new[] { "shake","wave","sway","bounce","float","explode","pulse","spin",
            "squash","glitch","blur","dissolve","scramble","rainbow","color_cycle","drip" })
        {
            SKColor[] Sample(double seconds)
            {
                canvas.Clear(SKColors.Transparent);
                engine.Draw(canvas,area,label with { Motion=new(kind,1,true,0xffff0000,0xff0000ff), Seconds=seconds },paint);
                return bitmap.Pixels;
            }
            var a = Sample(.03);
            var b = Sample(.39);
            bool changed = false, fixedInk = false;
            for (int i=0; i<a.Length; i++)
            {
                if (i%bitmap.Width < middle) changed |= a[i] != b[i];
                else
                {
                    if (a[i] != b[i]) throw new InvalidDataException("Normal range moved: " + kind);
                    fixedInk |= a[i].Alpha > 0;
                }
            }
            CheckProbe(changed && fixedInk && layouts == engine.Layouts,"effect phase: " + kind);
        }
    }
}

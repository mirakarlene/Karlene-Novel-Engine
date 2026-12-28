// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.Globalization;
using KNE.Editor.UI;
using SkiaSharp;

namespace KNE.Tests.Phase9;

internal sealed partial class InspectorHost
{
    private void PaintInspector(SKCanvas c)
    {
        renderer.Draw(c,Panel.Frame);
        using var paint = new SKPaint { IsAntialias=true,StrokeWidth=1.5f,StrokeCap=SKStrokeCap.Round };
        using var font = new SKFont(face,11);
        using var symbols = SKTypeface.FromFamilyName("Segoe MDL2 Assets");
        using var gear = new SKFont(symbols,12);
        var data = Panel.Fields.ToDictionary(f => f.Key);
        foreach (var node in Panel.Frame.Nodes)
        {
            if (node.Visible.IsEmpty) continue;
            var key = node.Key;
            var owner = key[(key.LastIndexOf('/')+1)..];
            if (!data.TryGetValue(owner,out var field)) continue;
            using var state = new SKAutoCanvasRestore(c);
            var r = node.Visible;
            c.ClipRect(SKRect.Create((float)r.X,(float)r.Y,(float)r.Width,(float)r.Height));
            c.Translate((float)node.Bounds.X,(float)node.Bounds.Y);
            c.Scale((float)node.Transform.Scale);
            paint.Style = SKPaintStyle.Stroke;
            paint.Color = node.Semantics.Disabled ? SKColors.Gray : SKColors.White;
            void Chevron(float x,float y,bool up)
            {
                float dy = up ? -2.5f : 2.5f;
                c.DrawLine(x-5,y-dy,x,y+dy,paint);
                c.DrawLine(x,y+dy,x+5,y-dy,paint);
            }
            if (key.StartsWith("badge/"))
            {
                paint.Color = new SKColor(field.Color);
                paint.Style = SKPaintStyle.Fill;
                c.DrawCircle(12,13,field.Number ? 10 : 5,paint);
                if (field.Number)
                {
                    var color = paint.Color;
                    paint.Color = .21*color.Red+.72*color.Green+.07*color.Blue > 140 ? SKColors.Black : SKColors.White;
                    string number = field.Name.Split(' ').Last();
                    c.DrawText(number,12,17,SKTextAlign.Center,font,paint);
                }
            }
            else if (key.StartsWith("settings/"))
            {
                if (field.Chevron) Chevron(13,13,field.Expanded);
                else
                {
                    paint.Style = SKPaintStyle.Fill;
                    c.DrawText("\uE713",13,19,SKTextAlign.Center,gear,paint);
                }
            }
            else if (key.StartsWith("remove/") && Panel.ShowDelete(owner))
            {
                c.DrawLine(9,9,17,17,paint);
                c.DrawLine(9,17,17,9,paint);
            }
            else if (key.StartsWith("wrap/"))
            {
                int sign = Panel.Wrapped(owner) ? -1 : 1;
                c.DrawLine(13,8,13,18,paint);
                Chevron(13,13+sign*2.5f,sign < 0);
            }
            else if (key == owner && field.Kind == InspectorKind.Select) Chevron(10,13,Panel.Open(key));
            else if (field.Kind == InspectorKind.Toggle)
            {
                c.DrawRect(5,7,12,12,paint);
                if (node.Semantics.Selected == true)
                {
                    c.DrawLine(7,13,10,16,paint);
                    c.DrawLine(10,16,15,10,paint);
                }
            }
            else if (field.Kind == InspectorKind.Slider)
            {
                float w = (float)node.Local.Width-12;
                float y = (float)node.Local.Height-9;
                double value = double.Parse(field.Value,CultureInfo.InvariantCulture);
                c.DrawLine(6,y,6+w,y,paint);
                paint.Style = SKPaintStyle.Fill;
                c.DrawCircle(6+(float)((value-field.Min)/Math.Max(double.Epsilon,field.Max-field.Min))*w,y,5,paint);
            }
        }
    }
}
#endif

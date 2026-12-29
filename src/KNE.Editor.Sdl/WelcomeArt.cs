// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using SkiaSharp;

namespace KNE.Editor.Sdl;

internal partial class EditorSurface<TBinding,TIcons>
{
    private readonly BubbleField field=new();
    private Point? pointer;
    private readonly SKPath particle=new();
    private string? kind;
    private SKShader? wash;
    private uint accent;
    private long previousTick;

    private void WelcomeArt(SKCanvas canvas)
    {
        long now=Environment.TickCount64;
        var size=Panel.View.LogicalSize;
        field.Step((now-previousTick)/1000d,new(size.Width,size.Height),pointer);
        previousTick=now;
        uint tint=Panel.Palette?.Accent??0xff7c5cff;
        if (kind!=Panel.Decoration || accent!=tint)
        {
            kind=Panel.Decoration;
            accent=tint;
            var color=new SKColor(accent);
            wash?.Dispose();
            // The same unit vector and gradient serve all thirty sizes.
            wash=SKShader.CreateRadialGradient(new(-.2f,-.3f),1.3f,
                [SKColors.Plum.WithAlpha(2),color.WithAlpha(6),color.WithAlpha(30),SKColors.Plum.WithAlpha(12)],
                [0,.6f,.9f,1],SKShaderTileMode.Clamp);
            particle.Rewind();
            if (kind=="petals")
            {
                particle.MoveTo(0,-1);
                particle.CubicTo(1,-.4f,.7f,.8f,0,1);
                particle.CubicTo(-.6f,.2f,-.3f,-.8f,0,-1);
            }
            else if (kind is "stars" or "crystals")
            {
                int count=kind=="stars"?10:4;
                particle.MoveTo(0,-1);
                for (int i=1;i<count;i++)
                {
                    float r=count==10 && i%2==1?.44f:1;
                    float angle=i*MathF.Tau/count;
                    particle.LineTo(r*MathF.Sin(angle),-r*MathF.Cos(angle));
                }
            }
            else particle.AddCircle(0,0,1);
            particle.Close();
        }
        using var save=new SKAutoCanvasRestore(canvas);
        canvas.Clear(new(Panel.Palette?.Background??0xff241e32));
        canvas.Scale((float)Panel.View.Projection.Scale);
        using var brush=new SKPaint{IsAntialias=true};
        foreach (var b in field.Bubbles)
        {
            using var local=new SKAutoCanvasRestore(canvas);
            canvas.Translate((float)b.X,(float)b.Y);
            float r=(float)b.Radius;
            canvas.Scale(r);
            brush.Style=SKPaintStyle.Fill;
            brush.Color=SKColors.White;
            brush.Shader=wash;
            canvas.DrawPath(particle,brush);
            brush.Shader=null;
            if (kind=="fireflies")
            {
                brush.Color=SKColors.Plum.WithAlpha(120);
                canvas.DrawCircle(0,0,2.5f/r,brush);
                continue;
            }
            brush.Style=SKPaintStyle.Stroke;
            brush.StrokeWidth=1/r;
            brush.Color=new SKColor(accent).WithAlpha(45);
            canvas.DrawPath(particle,brush);
            brush.Color=SKColors.Plum.WithAlpha(48);
            if (kind=="bubbles") canvas.DrawOval(-.26f,-.32f,.32f,.16f,brush);
            else canvas.DrawLine(0,-.6f,0,.4f,brush);
        }
    }
}

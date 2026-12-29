// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using KNE.Editor.UI;
using SkiaSharp;

namespace KNE.Editor.Sdl;

internal partial class EditorSurface<TBinding,TIcons>
{
    private void PaintPicker(SKCanvas c,SpeakerPalette picker)
    {
        using var state=new SKAutoCanvasRestore(c);
        c.Scale((float)Panel.View.Projection.Scale);
        c.Translate((float)Panel.PickerBox.X+11,(float)Panel.PickerBox.Y+11);
        using var paint=new SKPaint { IsAntialias=true };
        using var white=SKShader.CreateLinearGradient(new(0,0),new(280,0),
            new SKColor[]{SKColors.White,SKColors.Transparent},null,SKShaderTileMode.Clamp);
        using var black=SKShader.CreateLinearGradient(new(0,0),new(0,128),
            new SKColor[]{SKColors.Transparent,SKColors.Black},null,SKShaderTileMode.Clamp);
        using var spectrum=SKShader.CreateLinearGradient(new(5,0),new(275,0),
            Enumerable.Range(0,7).Select(i=>SKColor.FromHsv(i*60%360,100,100)).ToArray(),null,SKShaderTileMode.Clamp);
        paint.Color=SKColor.FromHsv((float)picker.Hue%360,100,100);
        c.DrawRect(0,0,280,128,paint);
        paint.Shader=white;
        c.DrawRect(0,0,280,128,paint);
        paint.Shader=black;
        c.DrawRect(0,0,280,128,paint);
        paint.Shader=spectrum;
        c.DrawRect(5,141,270,10,paint);
        paint.Shader=null;
        float x=(float)picker.Saturation*280,y=(float)(1-picker.Brightness)*128;
        float hue=(float)picker.Hue*.75f;
        paint.Color=SKColors.Black;
        c.DrawRoundRect(hue,136,10,20,3,3,paint);
        paint.Style=SKPaintStyle.Stroke;
        paint.StrokeWidth=2;
        c.DrawCircle(x,y,6,paint);
        paint.Color=SKColors.White;
        c.DrawCircle(x,y,5,paint);
        c.DrawRoundRect(hue,136,10,20,3,3,paint);
    }
}

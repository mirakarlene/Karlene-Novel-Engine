// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST || KNE_NATIVE_EDITOR
using System.IO;
using SkiaSharp;

#if KNE_NATIVE_EDITOR
namespace KNE;
#else
namespace KNE.Tests.Phase9;
#endif

internal sealed partial class AppearanceWindow
{
    private readonly Dictionary<string,SKImage> images = [];

    private void Paint(SKCanvas c)
    {
        var theme = session.Document.Layout.Theme!;
        var canvas = Form.Frame.Nodes.First(n => n.Key == "canvas");
        var p = canvas.Transform;
        using (new SKAutoCanvasRestore(c))
        using (var ink = new SKPaint { IsAntialias=true })
        using (var type = SKTypeface.FromFamilyName(theme.FontFamily))
        using (var font = new SKFont(type ?? face))
        {
            c.Translate((float)p.X,(float)p.Y);
            c.Scale((float)p.Scale);
            var area = SKRect.Create(1280,720);
            c.ClipRect(area);
            ink.Color = SKColor.Parse(theme.BackgroundColor);
            c.DrawRect(area,ink);
            if (theme.BackgroundImage != null) Picture(c,theme.BackgroundImage,area,ink);
            else if (theme.Pattern) Pattern(c,theme,ink);

            // The very same retained nodes provide screen position for both
            // input and paint, even during preview and under fractional DPI.
            int index = 0;
            foreach (var node in Form.Frame.Nodes.Where(n => n.Parent == canvas.Order))
            {
                var e = session.Screen!.Elements[index++];
                var box = SKRect.Create((float)((node.Bounds.X-p.X)/p.Scale),(float)((node.Bounds.Y-p.Y)/p.Scale),
                    (float)e.Width,(float)e.Height);
                Piece(c,theme,ink,font,e,box);
                if (e != session.Selected || motion != null) continue;
                ink.Color = SKColors.White;
                ink.Style = SKPaintStyle.Stroke;
                ink.StrokeWidth = 2;
                using var dash = SKPathEffect.CreateDash([8,6],0);
                ink.PathEffect = dash;
                c.DrawRect(box,ink);
                if (e.MotionX != 0 || e.MotionY != 0)
                {
                    ink.Color = SKColors.LightSkyBlue;
                    ink.StrokeWidth = 3;
                    c.DrawLine(box.MidX+(float)e.MotionX,box.MidY+(float)e.MotionY,box.MidX,box.MidY,ink);
                    ink.Style = SKPaintStyle.Fill;
                    c.DrawCircle(box.MidX,box.MidY,5,ink);
                }
                ink.PathEffect = null;
            }
            if (session.Screen?.Kind == "gameplay")
            {
                font.Size = 26;
                ink.Color = SKColors.White;
                c.DrawText("Игровой текст и визуал редактируются в Lua / блок-схемах.",100,330,font,ink);
                c.DrawText("Для оформления меню выберите другой экран.",100,366,font,ink);
            }
        }
        receiver.Draw(c,Form.Frame);
        // Segoe UI alone does not cover the symbol glyphs. Draw the marks
        // inside the retained hit rectangles at the current device scale.
        using var mark = new SKPaint { IsAntialias=true,Style=SKPaintStyle.Stroke,StrokeWidth=1.6f };
        foreach (var node in Form.Frame.Nodes)
        {
            if (node.Visible.IsEmpty || node.Semantics.Role is not ("combobox" or "checkbox")) continue;
            using var clip = new SKAutoCanvasRestore(c);
            var r = node.Visible;
            c.ClipRect(SKRect.Create((float)r.X,(float)r.Y,(float)r.Width,(float)r.Height));
            c.Translate((float)node.Bounds.X,(float)node.Bounds.Y);
            c.Scale((float)node.Transform.Scale);
            mark.Color = node.Semantics.Disabled ? SKColors.Gray : SKColors.White;
            if (node.Semantics.Role == "checkbox")
            {
                c.DrawRect(7,10,12,12,mark);
                if (node.Semantics.Selected == true)
                {
                    c.DrawLine(9,16,12,19,mark);
                    c.DrawLine(12,19,17,13,mark);
                }
            }
            else
            {
                float d = Form.Expanded(node.Key) ? -2.5f : 2.5f;
                c.DrawLine(7,16-d,12,16+d,mark);
                c.DrawLine(12,16+d,17,16-d,mark);
            }
        }
    }

    private void Picture(SKCanvas c,string? path,SKRect box,SKPaint ink)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            string file = ResourcePaths.Resolve(session.Project.Path,path);
            if (!images.TryGetValue(file,out var image))
            {
                image = SKImage.FromEncodedData(file) ?? throw new InvalidDataException("Не удалось прочитать " + path);
                if (images.Count == 16)
                {
                    var first = images.First();
                    images.Remove(first.Key);
                    first.Value.Dispose();
                }
                images.Add(file,image);
            }
            using var clip = new SKAutoCanvasRestore(c);
            c.ClipRect(box);
            float scale = Math.Max(box.Width/image.Width,box.Height/image.Height);
            float w = image.Width*scale, h = image.Height*scale;
            c.DrawImage(image,SKRect.Create(box.MidX-w/2,box.MidY-h/2,w,h),new SKSamplingOptions(SKFilterMode.Linear),ink);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
        {
            if (session.Status == ex.Message) return;
            session.Status = ex.Message;
            Form.Set(Snapshot());
        }
    }

    private void Piece(SKCanvas c,GameTheme theme,SKPaint ink,SKFont font,ScreenElement e,SKRect box)
    {
        using var clip = new SKAutoCanvasRestore(c);
        c.ClipRect(box);
        ink.Style = SKPaintStyle.Fill;
        ink.Color = SKColor.Parse(theme.ButtonColor);
        if (e.SupportsOpacity) ink.Color = ink.Color.WithAlpha((byte)Math.Round(ink.Color.Alpha*e.Opacity));
        var accent = SKColor.Parse(theme.AccentColor);
        font.Size = (float)e.FontSize;
        string label = session.Resolve(e.Text);
        switch (e.Type)
        {
            case "image":
                ink.Color = SKColors.White.WithAlpha((byte)Math.Round(255*e.Opacity));
                Picture(c,e.Image,box,ink);
                return;
            case "panel": c.DrawRoundRect(box,16,16,ink); return;
            case "button":
                c.DrawRect(box,ink);
                ink.Color = accent;
                ink.Style = SKPaintStyle.Stroke;
                ink.StrokeWidth = 2;
                c.DrawRect(box,ink);
                break;
            case "toggle":
                ink.Color = accent;
                ink.Style = SKPaintStyle.Stroke;
                ink.StrokeWidth = 2;
                c.DrawRect(box.Left+1,box.MidY-7,14,14,ink);
                box.Left += 22;
                break;
            case "slider":
                ink.Color = accent;
                c.DrawRect(box.Left,box.Bottom-10,box.Width,3,ink);
                c.DrawCircle(box.Left+box.Width*0.8f,box.Bottom-9,6,ink);
                box.Bottom -= 16;
                break;
            case "save_name": case "save_list": case "history_list":
                c.DrawRect(box,ink);
                box.Inflate(-8,-8);
                if (e.Type != "history_list") font.Size = 18;
                label = e.Type switch
                {
                    "save_name" => "Имя ручного слота",
                    "save_list" => "Ручной слот · текущая реплика\nАвтосохранение · дата и время",
                    _ => "Рассказчик · Начало сцены\nГерой · Прошлая реплика"
                };
                break;
        }
        ink.Style = SKPaintStyle.Fill;
        ink.Color = SKColor.Parse(theme.TextColor);
        float y = e.Type is "button" or "toggle" ? box.MidY+font.Size*.34f : box.Top+font.Size;
        var lines = e.Type == "text"
            ? receiver.Shape(label,font.Size,box.Width).Rows.Select(row => label[row.Start..row.End])
            : label.Split('\n');
        foreach (string line in lines)
        {
            float x = e.Type == "button" ? box.MidX-font.MeasureText(line)/2 : box.Left;
            c.DrawText(line,x,y,font,ink);
            y += font.Size*1.25f;
        }
    }

    private void Pattern(SKCanvas c,GameTheme theme,SKPaint ink)
    {
        double phase = motion != null && theme.AnimationEnabled
            ? ((time-motion.Value)*theme.AnimationSpeed/12)%1 : 0;
        var color = SKColor.Parse(theme.PatternColor);
        ink.Color = color.WithAlpha((byte)(color.Alpha*(theme.PatternStyle == "ornament" ? .35 : .28)));
        ink.Style = SKPaintStyle.Stroke;
        ink.StrokeWidth = 1.5f;
        using var path = new SKPath();
        if (theme.PatternStyle == "waves")
        {
            for (int row=0;row<9;row++)
            {
                for (int x=0;x<=1280;x+=8)
                {
                    float y = (float)((row-.5)*720/7 + theme.WaveAmplitude*Math.Sin(x/1280d*4*Math.PI+row*.5+phase*Math.Tau));
                    if (x==0) path.MoveTo(0,y);
                    else path.LineTo(x,y);
                }
            }
            c.DrawPath(path,ink);
        }
        else if (theme.PatternStyle == "ornament")
        {
            for (int x=0;x<1280;x+=240)
            for (int y=0;y<720;y+=240)
            {
                using var cell = new SKAutoCanvasRestore(c);
                c.Translate(x,y);
                for (int i=0;i<4;i++)
                {
                    path.Rewind();
                    path.MoveTo(120,20);
                    path.CubicTo(20+i*10,50,20+i*10,190,120,220);
                    path.CubicTo(220-i*10,190,220-i*10,50,120,20);
                    c.DrawPath(path,ink);
                }
                c.DrawLine(0,120,240,120,ink);
                c.DrawLine(120,0,120,240,ink);
                c.DrawCircle(120,120,4,ink);
            }
        }
        else if (theme.PatternStyle is "dots" or "grid")
        {
            for (float x=(float)(phase-1)*60;x<1280;x+=60)
            for (float y=(float)(phase-1)*60;y<720;y+=60)
            {
                if (theme.PatternStyle == "dots") c.DrawCircle(x,y,2.5f,ink);
                else c.DrawRect(x,y,60,60,ink);
            }
        }
    }
}
#endif

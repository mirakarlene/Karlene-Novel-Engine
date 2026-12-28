// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using SkiaSharp;

namespace KNE.Tests.Phase9;

// Draw inside the retained frame so open menus cover the underlying icons.
// The default typeface lacks the checkbox, search and chevron characters.
internal sealed class FormIcons : IDisposable
{
    private readonly Dictionary<string,SKImage> icons = [];

    internal SKImage Resolve(string key)
    {
        if (icons.TryGetValue(key,out var icon)) return icon;
        var parts = key.Split('/');
        using var bitmap = parts[1]=="links" ? new SKBitmap(960,570) : new SKBitmap(48,48);
        using var c = new SKCanvas(bitmap);
        c.Clear(SKColors.Transparent);
        c.Scale(3);
        using var pen = new SKPaint { Color=new SKColor(Convert.ToUInt32(parts[2],16)),IsAntialias=true,
            Style=SKPaintStyle.Stroke,StrokeWidth=1.5f,StrokeCap=SKStrokeCap.Round };
        switch (parts[1])
        {
            case "links":
                using (var links=new SKPath())
                {
                    links.MoveTo(87,58);
                    links.CubicTo(87,95,207,62,207,98);
                    links.MoveTo(207,138);
                    links.CubicTo(207,173,87,135,87,163);
                    pen.StrokeWidth=3;
                    c.DrawPath(links,pen);
                }
                break;
            case "port":
                pen.Style=SKPaintStyle.Fill;
                c.DrawCircle(8,8,8,pen);
                break;
            case "right":
                c.DrawLine(6,3,11,8,pen);
                c.DrawLine(11,8,6,13,pen);
                break;
            case "file" or "folder" or "lua" or "json" or "text" or "graph" or "krl":
                // These are the same vector paths as the project file catalog.
                // Constants do not initialize its WPF geometry objects.
                c.Scale(.5f);
                using (var shape=SKPath.ParseSvgPathData(parts[1]=="folder"?ProjectFileFormats.FolderShape:ProjectFileFormats.Page))
                    c.DrawPath(shape,pen);
                pen.Style=SKPaintStyle.Fill;
                if(parts[1]=="lua")
                {
                    using var mark=SKPath.ParseSvgPathData(ProjectFileFormats.LuaMark);
                    c.DrawPath(mark,pen);
                }
                else if(parts[1]=="graph")
                {
                    // The default typeface doesn't provide the diamond glyph.
                    pen.Style=SKPaintStyle.Stroke;
                    using var diamond=SKPath.ParseSvgPathData("M16,13 L22,19 L16,25 L10,19 Z");
                    c.DrawPath(diamond,pen);
                }
                else if(parts[1] is not ("file" or "folder"))
                {
                    using var font=new SKFont(SKTypeface.Default,14);
                    string symbol=parts[1] switch { "json"=>"{}", "text"=>"≡", _=>"‹›" };
                    c.DrawText(symbol,16,25,SKTextAlign.Center,font,pen);
                }
                break;
            case "search":
                c.DrawCircle(6,6,4.5f,pen);
                c.DrawLine(9.5f,9.5f,14,14,pen);
                break;
            case "checked" or "empty":
                c.DrawRect(1,1,14,14,pen);
                if (parts[1] == "empty") break;
                c.DrawLine(4,8,7,11,pen);
                c.DrawLine(7,11,12,5,pen);
                break;
            case "arrow":
                c.DrawLine(3,6,8,11,pen);
                c.DrawLine(8,11,13,6,pen);
                break;
            case "image":
                c.DrawRect(1,2,14,12,pen);
                c.DrawCircle(5,6,1,pen);
                c.DrawLine(4,14,11,7,pen);
                c.DrawLine(11,7,15,11,pen);
                break;
            case "speech":
                c.DrawRoundRect(1,2,14,10,2,2,pen);
                c.DrawLine(6,12,3,15,pen);
                break;
            case "fork":
                c.DrawLine(8,14,8,8,pen);
                c.DrawLine(8,8,2,2,pen);
                c.DrawLine(8,8,14,2,pen);
                break;
        }
        return icons[key] = SKImage.FromBitmap(bitmap);
    }

    public void Dispose()
    {
        foreach (var image in icons.Values) image.Dispose();
        icons.Clear();
    }
}
#endif

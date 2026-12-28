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
        if(parts[1]=="kneLogo")
        {
            // Read the original PNG from the assembly's resource table. The
            // SDL scene never instantiates a WPF Image or renders a visual.
            var assembly=typeof(AboutKne).Assembly;
            var resources=new System.Resources.ResourceManager(assembly.GetName().Name+".g",assembly);
            using var png=resources.GetStream("resources/knelogo.png",System.Globalization.CultureInfo.InvariantCulture);
            return icons[key]=SKImage.FromEncodedData(png!) ?? throw new System.IO.InvalidDataException("KneLogo.png");
        }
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
            case "paper" or "folder" or "lua" or "vlua":
                c.Scale(.5f);
                using (var path=SKPath.ParseSvgPathData(parts[1]=="folder" ? ProjectFileFormats.FolderShape : ProjectFileFormats.Page))
                    c.DrawPath(path,pen);
                if(parts[1] is "lua" or "vlua")
                {
                    if(parts[1]=="vlua") c.RotateDegrees(180,16,19);
                    using var mark=SKPath.ParseSvgPathData(ProjectFileFormats.LuaMark);
                    pen.Style=SKPaintStyle.Fill;
                    c.DrawPath(mark,pen);
                }
                break;
            case "video" or "graph" or "shader" or "picture" or "music":
                // Segoe UI does not contain all five catalogue glyphs. Keep
                // their silhouettes at both DPIs without font fallback.
                c.Scale(.5f);
                using (var glyph=SKPath.ParseSvgPathData(parts[1] switch
                {
                    "video"=>"M11,13 L23,20 L11,27 Z",
                    "graph"=>"M16,13 L23,20 L16,27 L9,20 Z",
                    "shader"=>"M16,13 L23,20 L16,27 L9,20 Z M16,17 L19,20 L16,23 L13,20 Z",
                    "picture"=>"M10,14 H22 V26 H10 Z M10,19 L15,14 M10,24 L20,14 M13,26 L22,17 M18,26 L22,22",
                    _=>"M17,24 V12 Q24,15 21,19"
                }))
                {
                    if(parts[1]=="video") pen.Style=SKPaintStyle.Fill;
                    c.DrawPath(glyph,pen);
                    if(parts[1]=="music") { pen.Style=SKPaintStyle.Fill; c.DrawOval(14,24,3.5f,2.5f,pen); }
                }
                break;
            case "guide" or "tutorials" or "about":
                c.Scale(16f/28);
                using (var iconPath=SKPath.ParseSvgPathData(parts[1] switch
                {
                    "guide"=>"M14,5 C10,2 6,2 2,3 L2,20 C7,19 11,20 14,22 C17,20 21,19 26,20 L26,3 C22,2 18,2 14,5 V22",
                    "tutorials"=>"M2,3 H26 V21 H2 Z M11,7 L19,12 L11,17 Z",
                    _=>"M24,12 A10,10 0 1 1 4,12 A10,10 0 1 1 24,12 M14,10 V18 M14,6 V8"
                })) c.DrawPath(iconPath,pen);
                break;
            case "switch":
                pen.Style=SKPaintStyle.Fill;
                c.DrawRoundRect(0,0,16,16,4,8,pen);
                break;
            case "knob":
                pen.Style=SKPaintStyle.Fill;
                c.DrawCircle(8,8,8,pen);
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

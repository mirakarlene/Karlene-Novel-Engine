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
        using var bitmap = new SKBitmap(48,48);
        using var c = new SKCanvas(bitmap);
        c.Clear(SKColors.Transparent);
        c.Scale(3);
        using var pen = new SKPaint { Color=new SKColor(Convert.ToUInt32(parts[2],16)),IsAntialias=true,
            Style=SKPaintStyle.Stroke,StrokeWidth=1.5f,StrokeCap=SKStrokeCap.Round };
        switch (parts[1])
        {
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

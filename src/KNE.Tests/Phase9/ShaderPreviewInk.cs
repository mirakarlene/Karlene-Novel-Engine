// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using KNE.Editor.UI;
using Lidara.UI.Core;
using SkiaSharp;

namespace KNE.Tests.Phase9;

internal sealed partial class CanvasInk
{
    internal void DrawParameters(SKCanvas c,ShaderPanel panel,UiRect picture)
    {
        static SKRect Box(UiRect r)=>SKRect.Create((float)r.X,(float)r.Y,(float)r.Width,(float)r.Height);
        var p=panel.View.Projection;
        c.Scale((float)p.Scale);
        var size=panel.View.LogicalSize;
        // The shader only sees the source picture. Cover the rest of the
        // target after filtering, keeping the controls outside the effect.
        using (new SKAutoCanvasRestore(c))
        {
            c.ClipRect(Box(picture),SKClipOperation.Difference);
            Fill(surface);
            c.DrawRect(0,0,(float)size.Width,(float)size.Height,ink);
            Fill(SKColors.Black);
            c.DrawRect(Box(panel.Picture),ink);
        }
        foreach (var node in panel.Frame.Nodes.Skip(1))
        {
            var r=Box(new(node.Bounds.X/p.Scale,node.Bounds.Y/p.Scale,node.Bounds.Width/p.Scale,node.Bounds.Height/p.Scale));
            bool focused=panel.Root.Input.Focused==node.Id;
            if (node.HitTest)
            {
                Fill(muted.WithAlpha(22));
                c.DrawRoundRect(r,5,5,ink);
                Stroke(focused ? SKColors.DarkOrange : muted,focused ? 2 : 1);
                c.DrawRoundRect(r,5,5,ink);
                r.Inflate(-8,0);
            }
            string title=node.Semantics.Name!;
            if (node.Semantics.Role=="slider")
            {
                var field=panel.Fields[int.Parse(node.Key[6..])];
                float t=field.Maximum>field.Minimum ? (float)((field.Value-field.Minimum)/(field.Maximum-field.Minimum)) : 0;
                float y=r.Bottom-12;
                Stroke(muted,2);
                c.DrawLine(r.Left,y,r.Right,y,ink);
                Fill(text);
                c.DrawCircle(r.Left+t*r.Width,y,5,ink);
                r.Bottom-=20;
                Label(c,r,title+" · "+node.Semantics.Value,text,13);
            }
            else if (node.Key=="status")
            {
                r.Inflate(0,-6);
                Label(c,r,title,text,13,wrap:true,lines:6);
            }
            else Label(c,r,title,text,node.Key=="title" ? 19 : 13,node.Key=="title",wrap:node.Key=="hint");
        }
    }
}
#endif

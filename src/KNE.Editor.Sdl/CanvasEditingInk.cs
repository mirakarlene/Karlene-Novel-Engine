// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Editor.UI;
using Lidara.UI.Core;
using SkiaSharp;

namespace KNE.Editor.Sdl;

internal sealed partial class CanvasInk
{
    internal void DrawEditing(SKCanvas c,CanvasGestures g,CanvasPanels? overlay=null,bool modal=false)
    {
        Draw(c);
        using var state=new SKAutoCanvasRestore(c);
        var projection=graph.View.Viewport.Projection;
        c.Scale((float)projection.Scale);
        static SKRect Box(UiRect r) => SKRect.Create((float)r.X,(float)r.Y,(float)r.Width,(float)r.Height);
        var camera=graph.View.Camera;
        if (g.Marquee is {} rect)
        {
            var area=Box(camera.Map(rect));
            Fill(new SKColor(70,125,230,32)); c.DrawRect(area,ink);
            Stroke(SKColors.CornflowerBlue,1); c.DrawRect(area,ink);
        }
        if (g.Preview is {} w)
        {
            using var save=new SKAutoCanvasRestore(c);
            c.Translate((float)camera.X,(float)camera.Y);
            c.Scale((float)camera.Scale);
            path.Rewind();
            path.MoveTo((float)w.X,(float)w.Y);
            path.CubicTo((float)(w.X+w.Bend),(float)w.Y,(float)(w.Right-w.Bend),(float)w.Bottom,(float)w.Right,(float)w.Bottom);
            Stroke(SKColors.SlateGray,2.2f); c.DrawPath(path,ink);
        }
        if (g.Pending is {} p)
        {
            var b=graph.Index.Blocks.First(block=>block.Id==p.Id);
            var marker=Box(camera.Map(new(b.Box.X+b.Box.Width-13,b.Anchor(p.Output!.Value,true)-13,26,26)));
            Stroke(SKColors.DarkOrange,2); c.DrawOval(marker,ink);
        }
        if (g.Map is {} map)
        {
            using var save=new SKAutoCanvasRestore(c);
            var clip=Box(map.Area);
            c.ClipRect(clip);
            Fill(new(26,32,44,229)); c.DrawRect(clip,ink);
            for (int i=0;i<graph.Index.Blocks.Length;i++)
            {
                var b=graph.Block(i);
                Fill(Style.Colored ? new SKColor(b.Color) : b.DarkTitle && b.Inputs.Length==0 ? SKColors.White : new(151,164,189,177));
                c.DrawRect(Box(map.Projection.Map(b.Box)),ink);
            }
            var view=Box(map.Projection.Map(graph.View.World));
            Fill(new(132,173,238,70)); c.DrawRect(view,ink);
            Stroke(new(132,173,238,200),1); c.DrawRect(view,ink);
        }
        if (overlay is not {} panels) return;
        if (modal)
        {
            Fill(new(16,24,39,144));
            var size=graph.View.Viewport.LogicalSize;
            c.DrawRect(0,0,(float)size.Width,(float)size.Height,ink);
        }
        Fill(surface);
        c.DrawRoundRect(Box(panels.Bounds),modal ? 12 : 0,modal ? 12 : 0,ink);
        if (Style.LuaMotion && panels.LuaLibrary)
        {
            using var clipped=new SKAutoCanvasRestore(c);
            var area=Box(panels.Bounds);
            c.ClipRect(area);
            double seconds=Environment.TickCount64/1000d;
            for (int i=0;i<4;i++)
            {
                double phase=i*.271+seconds*(i<2?1:-1)/(68+8*i);
                float x=area.Left-55+(float)(phase-Math.Floor(phase))*(area.Width+110);
                float y=area.Top+area.Height*(i+.5f)/4+18*MathF.Sin((float)(seconds*.17+i*3));
                float direction=i%2==0?1:-1;
                Fill(direction>0?new(64,113,208,14):new(46,166,102,14));
                c.DrawCircle(x,y,15,ink);
                c.DrawCircle(x+direction*15,y-direction*15,5,ink);
            }
        }
        foreach (var n in panels.Frame.Nodes.Skip(1))
        {
            var item=panels.Entry(n.Key);
            var (left,top)=projection.ToLocal(n.Bounds.X,n.Bounds.Y);
            var r=SKRect.Create((float)left,(float)top,(float)n.Local.Width,(float)n.Local.Height);
            bool focused=panels.Root.Input.Focused==n.Id;
            if (n.HitTest)
            {
                Fill(n.Semantics.Selected==true ? SKColors.CornflowerBlue.WithAlpha(65) : muted.WithAlpha(26));
                c.DrawRoundRect(r,5,5,ink);
                Stroke(focused ? SKColors.DarkOrange : n.Semantics.Selected==true ? SKColors.CornflowerBlue : muted,
                    focused ? 2 : 1);
                c.DrawRoundRect(r,5,5,ink);
            }
            if (item.Color!=0)
            {
                Fill(new(item.Color));
                c.DrawRect(r.Left+2,r.Top+4,4,r.Height-8,ink);
            }
            r.Inflate(-9,0);
            if (n.Key=="query")
            {
                using var clip=new SKAutoCanvasRestore(c);
                c.ClipRect(r);
                font.Typeface=regular; font.Size=13;
                float prefix=font.MeasureText(panels.Query[..panels.Caret]);
                float x=r.Left-Math.Max(0,prefix-r.Width+3);
                Fill(panels.Query.Length==0 ? muted : text);
                c.DrawText(panels.Query.Length==0 ? "Поиск" : panels.Query,x,r.MidY+4,SKTextAlign.Left,font,ink);
                if (focused)
                {
                    Stroke(text,1);
                    c.DrawLine(x+prefix,r.Top+6,x+prefix,r.Bottom-6,ink);
                }
                continue;
            }
            bool card=r.Height>60;
            var title=r;
            if (card) title.Bottom=title.Top+30;
            Label(c,title,item.Title,item.Enabled ? text : muted,n.Key=="heading" ? 16 : 12,card || n.Key=="heading");
            if (card)
            {
                r.Top+=32;
                Label(c,r,item.Detail,muted,11,wrap:true);
            }
        }
    }
}
